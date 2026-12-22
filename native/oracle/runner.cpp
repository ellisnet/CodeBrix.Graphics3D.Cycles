// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
// Renders a cbcOracleScene file through the public C host API and writes raw
// float32 RGBA films plus meta.json. The same source builds on every platform.
#include "cycles_host.h"
#include "json.h"
#include "sha256.h"
#include <algorithm>
#include <bit>
#include <chrono>
#include <climits>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iostream>
#include <map>
#include <memory>
#include <sstream>
#include <string>
#include <vector>

namespace fs = std::filesystem;
using oracle::Json;

namespace {

[[noreturn]] void fail(const std::string &message) { throw std::runtime_error(message); }

void check(int status, const std::string &call) {
  if (status == CBC_OK) return;
  char error[4096] = {}; uint64_t required = 0;
  cbc_host_error(error, sizeof(error), &required);
  fail(call + " returned " + std::to_string(status) + ": " + error);
}

std::string read_file(const fs::path &path) {
  std::ifstream file(path, std::ios::binary);
  if (!file) fail("Cannot read " + path.string());
  std::ostringstream content; content << file.rdbuf(); return content.str();
}

// The levels of a tiled image entry (provisional), served to the host's read callback; freed by its release callback.
struct TiledLevels {
  std::vector<std::string> levels;
  std::vector<std::pair<uint32_t, uint32_t>> sizes;
  uint64_t pixel_bytes = 0;
  static int read(void *user_data, uint32_t level, uint32_t x, uint32_t y, uint32_t width, uint32_t height, void *pixels, uint64_t row_bytes) {
    const auto &self = *static_cast<const TiledLevels *>(user_data);
    if (level >= self.levels.size()) return 1;
    const auto [w, h] = self.sizes[level];
    if (x > w || width > w - x || y > h || height > h - y) return 2;
    for (uint32_t row = 0; row < height; row++)
      std::memcpy(static_cast<char *>(pixels) + row * row_bytes, self.levels[level].data() + (uint64_t(y + row) * w + x) * self.pixel_bytes,
                  width * self.pixel_bytes);
    return 0;
  }
  static void release(void *user_data) { delete static_cast<TiledLevels *>(user_data); }
};

struct Loader {
  CBCHost host;
  fs::path directory;
  std::map<std::string, CBCNode> nodes;
  std::map<std::string, CBCImage> images;

  CBCNode node(const std::string &handle, const std::map<std::string, CBCNode> *local = nullptr) const {
    if (local) if (auto it = local->find(handle); it != local->end()) return it->second;
    auto it = nodes.find(handle);
    if (it == nodes.end()) fail("Unknown node handle: " + handle);
    return it->second;
  }

  void image(const Json &entry) {
    static const std::map<std::string, std::pair<uint32_t, uint32_t>> formats = {
      {"float", {CBC_IMAGE_FLOAT, 4}}, {"float4", {CBC_IMAGE_FLOAT4, 16}}, {"half", {CBC_IMAGE_HALF, 2}},
      {"half4", {CBC_IMAGE_HALF4, 8}}, {"byte", {CBC_IMAGE_BYTE, 1}}, {"byte4", {CBC_IMAGE_BYTE4, 4}},
      {"ushort", {CBC_IMAGE_USHORT, 2}}, {"ushort4", {CBC_IMAGE_USHORT4, 8}}};
    const auto &handle = entry.at("handle").string();
    auto format = formats.find(entry.at("format").string());
    if (format == formats.end()) fail("Unknown image format for " + handle);
    CBCImageConfig config = {sizeof(config), uint32_t(entry.at("width").as_int()), uint32_t(entry.at("height").as_int()), format->second.first, 0, {0}};
    auto pixels = read_file(directory / entry.at("file").string());
    if (pixels.size() != uint64_t(config.width) * config.height * format->second.second)
      fail("Raw pixel file size does not match " + handle);
    CBCImage image = 0;
    // Provisional (native/host/ABI.md "Tiled images"): `tiled` makes the entry a tiled image, `file` its level 0 and
    // `tiled.levels` the raw files of levels 1 and up (the caller's pixels: the author script writes them); `tiled.tileSize`
    // is the tile side (0 or absent: the default). The read callback copies the asked rectangle out of the level's file.
    if (auto tiled = entry.find("tiled")) {
      auto source = std::make_unique<TiledLevels>();
      source->pixel_bytes = format->second.second;
      source->levels.push_back(std::move(pixels));
      if (auto levels = tiled->find("levels")) for (auto &level : levels->items) source->levels.push_back(read_file(directory / level.string()));
      for (size_t level = 0; level < source->levels.size(); level++) {
        const uint64_t w = std::max<uint32_t>(1, config.width >> level), h = std::max<uint32_t>(1, config.height >> level);
        if (level > 31 || source->levels[level].size() != w * h * source->pixel_bytes)
          fail("Raw pixel file size of level " + std::to_string(level) + " does not match " + handle);
        source->sizes.emplace_back(uint32_t(w), uint32_t(h));
      }
      if (auto size = tiled->find("tileSize")) config.tile_size = uint32_t(size->as_int());
      check(cbc_host_image_create_tiled(host, &config, &TiledLevels::read, &TiledLevels::release, source.release(), &image),
            "cbc_host_image_create_tiled(" + handle + ")");
    } else
    check(cbc_host_image_create(host, &config, pixels.data(), pixels.size(), &image), "cbc_host_image_create(" + handle + ")");
    if (!images.emplace(handle, image).second) fail("Duplicate image handle: " + handle);
  }

  // Each value is written with the setter that matches the native socket kind.
  void set(CBCNode target, const std::string &socket, const Json &value, const std::map<std::string, CBCNode> *local) {
    const std::string where = "socket '" + socket + "'";
    if (socket == "image") {
      // An object binds UDIM tiles (PROVISIONAL): tile numbers to image handles, in document order.
      if (value.is(Json::Object)) {
        std::vector<uint32_t> tiles; std::vector<CBCImage> bound;
        for (auto &[key, handle] : value.fields) {
          if (key.empty() || key.size() > 10 || key.find_first_not_of("0123456789") != std::string::npos || std::stoull(key) > UINT32_MAX)
            fail("UDIM tile '" + key + "' of " + where + " is not a tile number");
          auto image = handle.is(Json::String) ? images.find(handle.string()) : images.end();
          if (image == images.end()) fail("Unknown image handle for UDIM tile " + key + " of " + where);
          tiles.push_back(uint32_t(std::stoull(key))); bound.push_back(image->second);
        }
        check(cbc_host_image_bind_tiles(host, target, tiles.data(), bound.data(), tiles.size()), "cbc_host_image_bind_tiles");
        return;
      }
      auto it = images.find(value.string());
      if (it == images.end()) fail("Unknown image handle for " + where);
      check(cbc_host_image_bind(host, target, it->second), "cbc_host_image_bind");
      return;
    }
    CBCPropertyInfo info = {sizeof(info), 0, 0, 0, 0, 0};
    check(cbc_host_property_info(host, target, socket.c_str(), &info), "cbc_host_property_info(" + socket + ")");
    const bool array = info.flags & CBC_PROPERTY_ARRAY;
    std::vector<const Json *> items;
    if (value.is(Json::Array)) for (auto &item : value.items) items.push_back(&item); else items.push_back(&value);
    auto floats = [&] {
      std::vector<float> out;
      std::function<void(const Json &)> flatten = [&](const Json &v) {
        if (v.is(Json::Array)) for (auto &item : v.items) flatten(item); else out.push_back(v.as_float());
      };
      flatten(value); return out;
    };
    switch (info.value_type) {
      case CBC_VALUE_BOOLEAN: case CBC_VALUE_INT: case CBC_VALUE_UINT: case CBC_VALUE_UINT64: {
        std::vector<int64_t> ints;
        for (auto item : items) {
          if (info.value_type == CBC_VALUE_BOOLEAN && !item->is(Json::Boolean)) fail(where + " expects booleans");
          ints.push_back(item->as_int());
        }
        if (!array && ints.size() != 1) fail(where + " expects one value");
        check(cbc_host_set_ints(host, target, socket.c_str(), ints.data(), ints.size()), "cbc_host_set_ints(" + socket + ")");
        return;
      }
      case CBC_VALUE_ENUM:
        if (value.is(Json::String)) check(cbc_host_set_string(host, target, socket.c_str(), value.text.c_str()), "cbc_host_set_string(" + socket + ")");
        else { int64_t v = value.as_int(); check(cbc_host_set_ints(host, target, socket.c_str(), &v, 1), "cbc_host_set_ints(" + socket + ")"); }
        return;
      case CBC_VALUE_FLOAT: case CBC_VALUE_COLOR: case CBC_VALUE_VECTOR: case CBC_VALUE_POINT: case CBC_VALUE_NORMAL:
      case CBC_VALUE_POINT2: case CBC_VALUE_TRANSFORM: case CBC_VALUE_FLOAT4: {
        auto values = floats();
        check(cbc_host_set_floats(host, target, socket.c_str(), values.data(), values.size()), "cbc_host_set_floats(" + socket + ")");
        return;
      }
      case CBC_VALUE_STRING:
        if (array) {
          std::vector<const char *> strings; for (auto item : items) strings.push_back(item->string().c_str());
          check(cbc_host_set_strings(host, target, socket.c_str(), strings.data(), strings.size()), "cbc_host_set_strings(" + socket + ")");
        } else check(cbc_host_set_string(host, target, socket.c_str(), value.string().c_str()), "cbc_host_set_string(" + socket + ")");
        return;
      case CBC_VALUE_NODE: {
        std::vector<CBCNode> handles;
        for (auto item : items) handles.push_back(item->is(Json::Null) ? 0 : node(item->string(), local));
        check(cbc_host_set_nodes(host, target, socket.c_str(), handles.data(), handles.size()), "cbc_host_set_nodes(" + socket + ")");
        return;
      }
      default: fail(where + " has a value kind this loader cannot express (" + std::to_string(info.value_type) + ")");
    }
  }

  void apply(CBCNode target, const Json *values, const std::map<std::string, CBCNode> *local) {
    if (!values) return;
    if (!values->is(Json::Object)) fail("'set' must be an object");
    for (auto &[socket, value] : values->fields) set(target, socket, value, local);
  }

  void graph(CBCNode shader, const Json &graph) {
    std::map<std::string, CBCNode> local;
    CBCNode output = 0; check(cbc_host_shader_output(host, shader, &output), "cbc_host_shader_output");
    local.emplace("output", output);
    std::vector<std::pair<CBCNode, const Json *>> pending;
    for (auto &entry : graph.at("nodes").items) {
      const auto &handle = entry.at("handle").string();
      CBCNode created = 0;
      check(cbc_host_shader_node(host, shader, entry.at("type").string().c_str(), &created), "cbc_host_shader_node(" + entry.at("type").string() + ")");
      if (!local.emplace(handle, created).second) fail("Duplicate graph handle: " + handle);
      pending.emplace_back(created, entry.find("set"));
    }
    for (auto &[created, values] : pending) apply(created, values, &local);
    if (auto links = graph.find("connect")) for (auto &link : links->items) {
      if (link.items.size() != 4) fail("Each connection is [from, output, to, input]");
      check(cbc_host_connect(host, node(link.items[0].string(), &local), link.items[1].string().c_str(),
                             node(link.items[2].string(), &local), link.items[3].string().c_str()),
            "cbc_host_connect(" + link.items[0].string() + "." + link.items[1].string() + " -> " +
                link.items[2].string() + "." + link.items[3].string() + ")");
    }
  }

  // Raw little-endian 32-bit arrays beside the scene (positionsFile, indicesFile, attribute file).
  template<typename T> std::vector<T> raw_array(const Json &name) const {
    const auto bytes = read_file(directory / name.string());
    if (bytes.size() % sizeof(T)) fail("Raw array file " + name.string() + " is not a whole number of 32-bit values");
    std::vector<T> values(bytes.size() / sizeof(T));
    if (!values.empty()) std::memcpy(values.data(), bytes.data(), bytes.size());
    return values;
  }

  void attributes(CBCNode target, const Json &geometry) {
    if (auto attributes = geometry.find("attributes")) for (auto &attribute : attributes->items) {
      static const std::map<std::string, uint32_t> values = {{"float", CBC_VALUE_FLOAT}, {"color", CBC_VALUE_COLOR},
        {"vector", CBC_VALUE_VECTOR}, {"point", CBC_VALUE_POINT}, {"normal", CBC_VALUE_NORMAL}, {"point2", CBC_VALUE_POINT2},
        {"transform", CBC_VALUE_TRANSFORM}, {"float4", CBC_VALUE_FLOAT4}, {"byte4", CBC_VALUE_BYTE4},
        {"quaternion", CBC_VALUE_QUATERNION}, {"spherical_harmonics_rest", CBC_VALUE_SPHERICAL_HARMONICS_REST}};
      static const std::map<std::string, uint32_t> domains = {{"mesh", CBC_ATTR_MESH}, {"face", CBC_ATTR_FACE},
        {"vertex", CBC_ATTR_VERTEX}, {"corner", CBC_ATTR_CORNER}, {"vertex_normal", CBC_ATTR_VERTEX_NORMAL},
        {"corner_normal", CBC_ATTR_CORNER_NORMAL}, {"corner_byte", CBC_ATTR_CORNER_BYTE}, {"curve", CBC_ATTR_CURVE},
        {"curve_key", CBC_ATTR_CURVE_KEY}, {"curve_key_normal", CBC_ATTR_CURVE_KEY_NORMAL}};
      const auto &name = attribute.at("name").string();
      auto value = values.find(attribute.at("value").string()); auto domain = domains.find(attribute.at("domain").string());
      if (value == values.end() || domain == domains.end()) fail("Unknown attribute value or domain for " + name);
      uint32_t flags = 0;
      if (auto f = attribute.find("flags")) for (auto &flag : f->items)
        flags |= flag.string() == "standard" ? uint32_t(CBC_ATTR_STANDARD) : flag.string() == "subdivision" ? uint32_t(CBC_ATTR_SUBDIVISION) : (fail("Unknown attribute flag"), 0u);
      CBCAttributeConfig config = {sizeof(config), value->second, domain->second, flags, {0}};
      if (auto data = attribute.find("data")) {
        std::vector<float> floats; for (auto &v : data->items) floats.push_back(v.as_float());
        check(cbc_host_attribute_floats(host, target, name.c_str(), &config, floats.data(), floats.size()), "cbc_host_attribute_floats(" + name + ")");
      } else if (auto file = attribute.find("file")) {
        if (value->second == CBC_VALUE_BYTE4) {
          auto bytes = read_file(directory / file->string());
          check(cbc_host_attribute_bytes(host, target, name.c_str(), &config, reinterpret_cast<const uint8_t *>(bytes.data()), bytes.size()), "cbc_host_attribute_bytes(" + name + ")");
        } else {
          auto floats = raw_array<float>(*file);
          check(cbc_host_attribute_floats(host, target, name.c_str(), &config, floats.data(), floats.size()), "cbc_host_attribute_floats(" + name + ")");
        }
      } else {
        std::vector<uint8_t> bytes; for (auto &v : attribute.at("bytes").items) bytes.push_back(uint8_t(v.as_int()));
        check(cbc_host_attribute_bytes(host, target, name.c_str(), &config, bytes.data(), bytes.size()), "cbc_host_attribute_bytes(" + name + ")");
      }
    }
  }

  // Curve geometry: keys (x, y, z triples), radius and firstKey, inline or as keysFile, radiusFile and firstKeyFile;
  // optional shape ("ribbon", "thick", "thick_linear") and attributes. curve_shader is a socket in "set".
  void hair(CBCNode target, const Json &hair) {
    std::vector<float> xyz, radius; std::vector<uint32_t> first;
    if (auto file = hair.find("keysFile")) xyz = raw_array<float>(*file); else for (auto &v : hair.at("keys").items) xyz.push_back(v.as_float());
    if (auto file = hair.find("radiusFile")) radius = raw_array<float>(*file); else for (auto &v : hair.at("radius").items) radius.push_back(v.as_float());
    if (auto file = hair.find("firstKeyFile")) first = raw_array<uint32_t>(*file); else for (auto &v : hair.at("firstKey").items) first.push_back(uint32_t(v.as_int()));
    if (xyz.size() % 3 || xyz.size() / 3 != radius.size()) fail("Curve keys must be complete triples with one radius each");
    check(cbc_host_curves(host, target, xyz.data(), radius.data(), radius.size(), first.data(), first.size()), "cbc_host_curves");
    if (auto shape = hair.find("shape")) {
      static const std::map<std::string, uint32_t> shapes = {{"ribbon", CBC_CURVE_RIBBON}, {"thick", CBC_CURVE_THICK}, {"thick_linear", CBC_CURVE_THICK_LINEAR}};
      auto found = shapes.find(shape->string()); if (found == shapes.end()) fail("Unknown curve shape: " + shape->string());
      check(cbc_host_curve_shape(host, target, found->second), "cbc_host_curve_shape");
    }
    // Optional deformation motion: steps time-ordered key arrays, the center step equal to "keys" (cbc_host_curve_motion).
    if (auto motion = hair.find("motion")) {
      std::vector<float> steps_xyz, steps_radius;
      if (auto file = motion->find("keysFile")) steps_xyz = raw_array<float>(*file); else for (auto &v : motion->at("keys").items) steps_xyz.push_back(v.as_float());
      if (auto file = motion->find("radiusFile")) steps_radius = raw_array<float>(*file); else if (auto values = motion->find("radius")) for (auto &v : values->items) steps_radius.push_back(v.as_float());
      if (steps_xyz.size() % 3 || (!steps_radius.empty() && steps_radius.size() != steps_xyz.size() / 3)) fail("Curve motion keys must be complete triples with one radius each, or no radii");
      check(cbc_host_curve_motion(host, target, uint32_t(motion->at("steps").as_int()), steps_xyz.data(), steps_radius.empty() ? nullptr : steps_radius.data(), steps_xyz.size() / 3), "cbc_host_curve_motion");
    }
    attributes(target, hair);
  }

  // Point cloud geometry: positions (x, y, z triples) and radius, inline or as positionsFile and radiusFile; optional
  // attributes and deformation motion ("motion": steps, positions and radius, time-ordered). shader is a socket in "set".
  void points(CBCNode target, const Json &points) {
    std::vector<float> xyz, radius;
    if (auto file = points.find("positionsFile")) xyz = raw_array<float>(*file); else for (auto &v : points.at("positions").items) xyz.push_back(v.as_float());
    if (auto file = points.find("radiusFile")) radius = raw_array<float>(*file); else for (auto &v : points.at("radius").items) radius.push_back(v.as_float());
    if (xyz.size() % 3 || xyz.size() / 3 != radius.size()) fail("Point positions must be complete triples with one radius each");
    check(cbc_host_points(host, target, xyz.data(), radius.data(), radius.size()), "cbc_host_points");
    attributes(target, points);
    if (auto motion = points.find("motion")) {
      std::vector<float> positions, radii;
      for (auto &v : motion->at("positions").items) positions.push_back(v.as_float());
      for (auto &v : motion->at("radius").items) radii.push_back(v.as_float());
      if (positions.size() % 3 || positions.size() / 3 != radii.size()) fail("Point motion must be complete triples with one radius each");
      check(cbc_host_point_motion(host, target, uint32_t(motion->at("steps").as_int()), positions.data(), radii.data(), radii.size()), "cbc_host_point_motion");
    }
  }

  // The particles of a particle system ("particles": index, age, lifetime, location, rotation, size, velocity, angularVelocity).
  void particles(CBCNode target, const Json &particles) {
    std::vector<uint32_t> index; std::vector<float> values;
    for (auto &particle : particles.items) {
      auto vector = [&](const char *name, size_t size) {
        const auto &items = particle.at(name).items; if (items.size() != size) fail(std::string("Wrong particle vector size: ") + name);
        for (auto &v : items) values.push_back(v.as_float());
      };
      index.push_back(uint32_t(particle.at("index").as_int()));
      values.push_back(particle.at("age").as_float()); values.push_back(particle.at("lifetime").as_float());
      vector("location", 3); vector("rotation", 4); values.push_back(particle.at("size").as_float()); vector("velocity", 3); vector("angularVelocity", 3);
    }
    check(cbc_host_particles(host, target, index.data(), values.data(), index.size()), "cbc_host_particles");
  }

  void mesh(CBCNode target, const Json &mesh) {
    std::vector<float> xyz; std::vector<uint32_t> indices;
    if (auto file = mesh.find("positionsFile")) xyz = raw_array<float>(*file);
    else for (auto &v : mesh.at("positions").items) xyz.push_back(v.as_float());
    if (auto file = mesh.find("indicesFile")) indices = raw_array<uint32_t>(*file);
    else for (auto &v : mesh.at("indices").items) indices.push_back(uint32_t(v.as_int()));
    if (xyz.size() % 3 || indices.size() % 3) fail("Mesh positions and indices must be complete triples");
    check(cbc_host_mesh(host, target, xyz.data(), xyz.size() / 3, indices.data(), indices.size() / 3), "cbc_host_mesh");
    attributes(target, mesh);
    // Optional deformation motion: steps time-ordered position arrays, the
    // center step equal to "positions" (cbc_host_motion_positions).
    if (auto motion = mesh.find("motion")) {
      std::vector<float> positions;
      for (auto &v : motion->at("positions").items) positions.push_back(v.as_float());
      check(cbc_host_motion_positions(host, target, uint32_t(motion->at("steps").as_int()), positions.data(), positions.size()),
            "cbc_host_motion_positions");
    }
  }

  // Subdivision cage: positions (x, y, z triples), faceCorners (corners per face) and corners (vertex indices in face
  // order), cbc_host_subd_mesh; optional attributes as for a mesh (their flags add CBC_ATTR_SUBDIVISION themselves).
  void subdivision(CBCNode target, const Json &cage) {
    std::vector<float> xyz; std::vector<uint32_t> counts, corners;
    for (auto &v : cage.at("positions").items) xyz.push_back(v.as_float());
    for (auto &v : cage.at("faceCorners").items) counts.push_back(uint32_t(v.as_int()));
    for (auto &v : cage.at("corners").items) corners.push_back(uint32_t(v.as_int()));
    if (xyz.size() % 3) fail("Subdivision cage positions must be complete triples");
    check(cbc_host_subd_mesh(host, target, xyz.data(), xyz.size() / 3, counts.data(), counts.size(), corners.data(), corners.size()), "cbc_host_subd_mesh");
    attributes(target, cage);
  }

  void entry(const Json &entry) {
    const auto &handle = entry.at("handle").string();
    CBCNode target = 0;
    if (auto singleton = entry.find("scene")) check(cbc_host_scene_node(host, singleton->string().c_str(), &target), "cbc_host_scene_node(" + singleton->string() + ")");
    else check(cbc_host_create_node(host, entry.at("create").string().c_str(), &target), "cbc_host_create_node(" + entry.at("create").string() + ")");
    if (!nodes.emplace(handle, target).second) fail("Duplicate node handle: " + handle);
    if (auto g = entry.find("graph")) graph(target, *g);
    if (auto m = entry.find("mesh")) mesh(target, *m);
    if (auto c = entry.find("subdivision")) subdivision(target, *c);
    if (auto h = entry.find("hair")) hair(target, *h);
    if (auto p = entry.find("points")) points(target, *p);
    if (auto p = entry.find("particles")) particles(target, *p);
    apply(target, entry.find("set"), nullptr);
  }
};

struct Options { fs::path scene, output; std::string backend, label; uint32_t threads = 4; };

template<typename PassFilm>
void read_passes(CBCHost host, size_t pixels, uint32_t repeat, std::vector<PassFilm> &out) {
  uint64_t required = 0;
  if (const int status = cbc_host_render_passes_json(host, nullptr, 0, &required); status != CBC_SMALL_BUFFER)
    check(status, "cbc_host_render_passes_json");
  std::string text(size_t(required), '\0');
  check(cbc_host_render_passes_json(host, text.data(), text.size(), &required), "cbc_host_render_passes_json");
  text.resize(std::strlen(text.c_str()));
  const auto list = oracle::JsonReader(text).document();
  size_t index = 0;
  for (auto &entry : list.at("passes").items) {
    const auto &name = entry.at("name").string();
    if (name == "Combined") continue;
    if (repeat == 0) {
      PassFilm pass; pass.name = name; pass.type = entry.at("type").is(Json::String) ? entry.at("type").string() : "";
      pass.components = uint32_t(entry.at("components").as_int()); pass.written = entry.at("written").boolean;
      out.push_back(std::move(pass));
    }
    if (index >= out.size() || out[index].name != name) fail("The captured pass list changed between repeats");
    auto &pass = out[index++];
    if (!pass.written) continue;
    std::vector<float> values(pixels * pass.components);
    uint32_t components = 0; required = 0;
    check(cbc_host_pass_floats(host, name.c_str(), values.data(), values.size(), &required, &components), "cbc_host_pass_floats(" + name + ")");
    if (components != pass.components || required != values.size()) fail("Pass " + name + " changed shape");
    pass.films.push_back(std::move(values));
  }
  if (index != out.size()) fail("The captured pass list changed between repeats");
}

// The runtime identifier this runner was built for (recorded in meta.json beside wgslArithmetic).
constexpr const char *runner_rid() {
#if defined(__ANDROID__) && defined(__aarch64__)
  return "android-arm64";
#elif defined(__ANDROID__) && defined(__x86_64__)
  return "android-x64";
#elif defined(__APPLE__) && defined(__aarch64__)
  return "osx-arm64";
#elif defined(__APPLE__) && defined(__x86_64__)
  return "osx-x64";
#elif defined(_WIN32) && defined(_M_ARM64)
  return "win-arm64";
#elif defined(_WIN32)
  return "win-x64";
#elif defined(__linux__) && defined(__aarch64__)
  return "linux-arm64";
#elif defined(__linux__) && defined(__x86_64__)
  return "linux-x64";
#else
  return "unknown";
#endif
}

// A run that asked for a pipeline cache states on stderr what it did (never in meta.json: films and their
// records do not depend on it).
void report_pipeline_cache(CBCHost host) {
  uint64_t required = 0;
  if (cbc_host_device_report_json(host, nullptr, 0, &required) != CBC_SMALL_BUFFER || !required) return;
  std::string text(size_t(required), '\0');
  if (cbc_host_device_report_json(host, text.data(), required, &required) != CBC_OK) return;
  const auto at = text.find("\"pipelineCache\":{\"active\":true");
  if (at != std::string::npos) std::fprintf(stderr, "codebrix_cycles_oracle %s\n", text.substr(at, text.find('}', text.find("\"failure\"", at)) - at + 1).c_str());
}

// The WebGPU device report's wgslArithmetic (empty for the CPU and Metal backends): which CPU oracle's
// rounding the WGSL reproduced, so compare.py judges the film against that ISA family's CPU film.
// GPU receives the address of the GPU in use (webgpu.gpu.address; empty where the platform gives none), so that a film
// states which card of several made it.
std::string wgsl_arithmetic(CBCHost host, std::string &gpu) {
  uint64_t required = 0;
  if (cbc_host_device_report_json(host, nullptr, 0, &required) != CBC_SMALL_BUFFER || !required) return {};
  std::string text(size_t(required), '\0');
  if (cbc_host_device_report_json(host, text.data(), required, &required) != CBC_OK) return {};
  text.resize(text.find('\0') == std::string::npos ? text.size() : text.find('\0'));
  const auto report = oracle::JsonReader(text).document();
  if (const auto *webgpu = report.find("webgpu"))
    if (const auto *device = webgpu->find("gpu"))
      if (const auto *address = device->find("address"); address && address->is(Json::String)) gpu = address->string();
  const auto *value = report.find("wgslArithmetic");
  return value && value->is(Json::String) ? value->string() : std::string();
}

Options parse(int argc, char **argv) {
  Options options;
  for (int i = 1; i < argc; ++i) {
    std::string key = argv[i];
    if (i + 1 >= argc) fail("Missing value for " + key);
    std::string value = argv[++i];
    if (key == "--scene") options.scene = value; else if (key == "--output") options.output = value;
    else if (key == "--backend") options.backend = value; else if (key == "--label") options.label = value;
    else if (key == "--threads") options.threads = uint32_t(std::stoul(value));
    else fail("Unknown option " + key);
  }
  if (options.scene.empty() || options.output.empty() || options.backend.empty())
    fail("Usage: codebrix_cycles_oracle --scene FILE --backend cpu|cpu-embree|metal|webgpu --output DIR [--label NAME] [--threads N]");
  if (options.label.empty()) options.label = options.backend;
  return options;
}

int run(int argc, char **argv) {
  static_assert(std::endian::native == std::endian::little, "Films are written as little-endian float32");
  auto options = parse(argc, argv);
  // cpu-embree: the product CPU device with Embree (CBC_HOST_CPU), judged against the BVH2 CPU oracle (cpu).
  const std::map<std::string, uint32_t> backends = {{"cpu", CBC_HOST_CPU_REFERENCE}, {"metal", CBC_HOST_METAL}, {"webgpu", CBC_HOST_WEBGPU},
                                                    {"cpu-embree", CBC_HOST_CPU}};
  auto backend = backends.find(options.backend);
  if (backend == backends.end()) fail("Unknown backend " + options.backend);
  const auto text = read_file(options.scene);
  const auto scene_sha = oracle::sha256(text.data(), text.size());
  const auto scene = oracle::JsonReader(text).document();
  if (scene.at("cbcOracleScene").as_int() != 1) fail("Unsupported cbcOracleScene version");
  // Results are never overwritten: every run needs a new or empty directory.
  if (fs::exists(options.output) && !fs::is_empty(options.output))
    fail("Output directory is not empty; use a new directory: " + options.output.string());
  fs::create_directories(options.output);
  const auto &render = scene.at("render");
  const uint32_t width = uint32_t(render.at("width").as_int()), height = uint32_t(render.at("height").as_int());
  const uint32_t samples = uint32_t(render.at("samples").as_int());
  const uint32_t repeats = render.find("repeats") ? uint32_t(render.at("repeats").as_int()) : 2;
  if (!repeats) fail("render.repeats must be positive");
  // Provisional: the render threads a scene pins (it overrides --threads). A tiled image's Linear and Cubic lookups depend
  // in their last bits on the pool slot Cycles' texture cache gave each tile, which follows the order of the loads: only
  // one CPU thread fixes that order, and with it the CPU film from one process to the next.
  if (auto threads = render.find("threads")) {
    if (!threads->is(Json::Number) || threads->as_int() < 1 || threads->as_int() > 1024) fail("render.threads must be a number from 1 to 1024");
    options.threads = uint32_t(threads->as_int());
  }
  const fs::path directory = options.scene.parent_path();
  if (auto color = scene.find("colorConfig"); color && !color->is(Json::Null))
    check(cbc_host_color_config_path((directory / color->string()).string().c_str()), "cbc_host_color_config_path");

  // Oracle runs keep a known cache state: compile failures and times stay visible
  // and no run reads a user cache. A run that wants a cache sets
  // CODEBRIX_CYCLES_PIPELINE_CACHE_DIR (native/DEVICE.md "Pipeline cache").
  CBCPipelineCacheConfig cache = {sizeof(cache), CBC_HOST_ABI, CBC_PIPELINE_CACHE_OFF, 0, {0}};
  check(cbc_host_pipeline_cache_config(&cache, nullptr), "cbc_host_pipeline_cache_config");
  CBCHostConfig config = {sizeof(config), CBC_HOST_ABI, backend->second, options.threads, {0}, 0, 0};
  CBCHost host = 0; check(cbc_host_create(&config, &host), "cbc_host_create(" + options.backend + ")");
  Loader loader{host, directory, {}, {}};
  if (auto subdivisions = render.find("curveSubdivisions")) check(cbc_host_curve_subdivisions(host, uint32_t(subdivisions->as_int())), "cbc_host_curve_subdivisions");
  // Provisional (native/host/ABI.md "Images"): Cycles' texture limit, set before any render loads an image.
  if (auto limit = render.find("textureLimit")) {
    if (limit->as_int() < 0 || limit->as_int() > INT_MAX) fail("render.textureLimit must be 0 to INT_MAX");
    check(cbc_host_texture_limit(host, uint32_t(limit->as_int())), "cbc_host_texture_limit");
  }
  // Provisional (native/host/ABI.md "Scene authoring"): Cycles' BVH spatial splits, a boolean.
  if (auto split = render.find("bvhSpatialSplit")) {
    if (!split->is(Json::Boolean)) fail("render.bvhSpatialSplit must be true or false");
    check(cbc_host_bvh_spatial_split(host, split->boolean ? 1u : 0u), "cbc_host_bvh_spatial_split");
  }
  // Provisional (native/host/ABI.md "Tiled rendering"): Cycles' tile size; the host refuses sizes Cycles would change.
  if (auto tiles = render.find("tileSize")) {
    if (!tiles->is(Json::Number) || tiles->as_int() < 0 || tiles->as_int() > 8192) fail("render.tileSize must be a number from 0 to 8192");
    check(cbc_host_tile_size(host, uint32_t(tiles->as_int())), "cbc_host_tile_size");
  }
  std::vector<std::vector<float>> films;
  std::vector<double> seconds;
  // Named passes the scene created ("pass" nodes), read after every repeat with
  // cbc_host_pass_floats: one entry per pass, its films in repeat order.
  struct PassFilm { std::string name, type; uint32_t components = 0; bool written = false; std::vector<std::vector<float>> films; };
  std::vector<PassFilm> pass_films;
  std::string arithmetic, gpu_address;
  // A bake scene ("render": {"bake": {"object": HANDLE, "type": NAME, "flags": [...], "uv": NAME, "aov": NAME}}): each repeat
  // is a cbc_host_bake of the object's UV layout at the render size and samples; its film has the bake's components per pixel.
  const Json *bake = render.find("bake");
  uint32_t film_components = 4;
  std::string bake_json;
  try {
    if (auto images = scene.find("images")) for (auto &image : images->items) loader.image(image);
    for (auto &entry : scene.at("nodes").items) loader.entry(entry);
    CBCRenderConfig render_config = {sizeof(render_config), width, height, samples, {0}};
    if (bake) {
      static const char *const types[] = {"combined", "emission", "background", "ao", "diffuse", "diffuse_direct", "diffuse_indirect", "diffuse_color",
        "glossy", "glossy_direct", "glossy_indirect", "glossy_color", "transmission", "transmission_direct", "transmission_indirect", "transmission_color",
        "position", "normal", "uv", "roughness", "object_id", "material_id", "depth", "mist", "aov_color", "aov_value"};
      static_assert(std::size(types) == CBC_BAKE_AOV_VALUE - CBC_BAKE_COMBINED + 1, "Bake type names");
      const std::string type = bake->at("type").string();
      const auto found = std::find_if(std::begin(types), std::end(types), [&](const char *name) { return type == name; });
      if (found == std::end(types)) fail("Unknown bake type " + type);
      uint32_t flags = 0;
      std::string flag_json;
      if (auto list = bake->find("flags")) for (auto &flag : list->items) {
        flags |= flag.string() == "use_camera" ? uint32_t(CBC_BAKE_USE_CAMERA) : flag.string() == "include_albedo" ? uint32_t(CBC_BAKE_INCLUDE_ALBEDO) : (fail("Unknown bake flag " + flag.string()), 0u);
        flag_json += (flag_json.empty() ? "" : ", ") + oracle::json_quote(flag.string());
      }
      const std::string uv = bake->find("uv") ? bake->at("uv").string() : std::string(), aov = bake->find("aov") ? bake->at("aov").string() : std::string();
      CBCBakeConfig bake_config = {sizeof(bake_config), width, height, samples, uint32_t(CBC_BAKE_COMBINED + (found - std::begin(types))), flags, {0},
                                   loader.node(bake->at("object").string()), uv.empty() ? nullptr : uv.c_str(), aov.empty() ? nullptr : aov.c_str(), 0};
      uint64_t required = 0;
      if (const int status = cbc_host_bake(host, &bake_config, nullptr, 0, &required, &film_components); status != CBC_SMALL_BUFFER) check(status, "cbc_host_bake (size)");
      for (uint32_t i = 0; i < repeats; ++i) {
        std::vector<float> film(static_cast<size_t>(required));
        auto start = std::chrono::steady_clock::now();
        check(cbc_host_bake(host, &bake_config, film.data(), film.size(), &required, &film_components), "cbc_host_bake");
        seconds.push_back(std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count());
        films.push_back(std::move(film));
      }
      bake_json = ",\n  \"bake\": {\"object\": " + oracle::json_quote(bake->at("object").string()) + ", \"type\": " + oracle::json_quote(type) +
                  ", \"flags\": [" + flag_json + "]}";
    }
    for (uint32_t i = 0; i < repeats && !bake; ++i) {
      std::vector<float> film(size_t(width) * height * 4);
      auto start = std::chrono::steady_clock::now();
      check(cbc_host_render(host, &render_config, film.data(), film.size()), "cbc_host_render");
      seconds.push_back(std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count());
      films.push_back(std::move(film));
      read_passes(host, size_t(width) * height, i, pass_films);
    }
    if (options.backend == "webgpu") arithmetic = wgsl_arithmetic(host, gpu_address);
  } catch (...) { cbc_host_destroy(host); throw; }
  report_pipeline_cache(host);
  check(cbc_host_destroy(host), "cbc_host_destroy");

  std::vector<std::string> hashes;
  for (size_t i = 0; i < films.size(); ++i) {
    std::ofstream file(options.output / ("film-" + std::to_string(i) + ".f32"), std::ios::binary);
    file.write(reinterpret_cast<const char *>(films[i].data()), std::streamsize(films[i].size() * sizeof(float)));
    if (!file) fail("Cannot write film " + std::to_string(i));
    hashes.push_back(oracle::sha256(films[i].data(), films[i].size() * sizeof(float)));
  }
  bool identical = true; double maximum = 0;
  for (size_t i = 1; i < films.size(); ++i) for (size_t j = 0; j < films[i].size(); ++j) {
    if (std::memcmp(&films[i][j], &films[0][j], sizeof(float)) != 0) identical = false;
    maximum = std::max(maximum, double(std::fabs(films[i][j] - films[0][j])));
  }
  auto list = [](auto &values, auto format) {
    std::string out = "["; for (size_t i = 0; i < values.size(); ++i) out += (i ? "," : "") + format(values[i]); return out + "]";
  };
  // Pass films: pass-K-N.f32 (K the pass's position in the list, N the repeat),
  // float32 little-endian, components per pixel as listed, lower-left origin.
  // Scenes without named passes write no pass fields, so their meta.json is unchanged.
  std::string passes_json;
  for (size_t k = 0; k < pass_films.size(); ++k) {
    auto &pass = pass_films[k];
    std::vector<std::string> pass_hashes;
    for (size_t i = 0; i < pass.films.size(); ++i) {
      const auto file_name = "pass-" + std::to_string(k) + "-" + std::to_string(i) + ".f32";
      std::ofstream file(options.output / file_name, std::ios::binary);
      file.write(reinterpret_cast<const char *>(pass.films[i].data()), std::streamsize(pass.films[i].size() * sizeof(float)));
      if (!file) fail("Cannot write " + file_name);
      pass_hashes.push_back(oracle::sha256(pass.films[i].data(), pass.films[i].size() * sizeof(float)));
    }
    passes_json += std::string(k ? "," : "") + "\n    {\"index\": " + std::to_string(k) + ", \"name\": " + oracle::json_quote(pass.name) +
                   ", \"type\": " + oracle::json_quote(pass.type) + ", \"components\": " + std::to_string(pass.components) +
                   ", \"written\": " + (pass.written ? "true" : "false") +
                   ", \"filmSha256\": " + list(pass_hashes, [](const std::string &h) { return "\"" + h + "\""; }) + "}";
  }
  std::ostringstream meta;
  meta.precision(17);
  meta << "{\n  \"sceneId\": " << oracle::json_quote(scene.at("id").string())
       << ",\n  \"sceneSha256\": \"" << scene_sha << "\",\n  \"backend\": " << oracle::json_quote(options.label)
       << ",\n  \"hostBackend\": " << oracle::json_quote(options.backend) << ",\n  \"hostAbi\": " << cbc_host_abi_version()
       << ",\n  \"rid\": \"" << runner_rid() << '"'
       << (arithmetic.empty() ? std::string() : ",\n  \"wgslArithmetic\": " + oracle::json_quote(arithmetic))
       << (gpu_address.empty() ? std::string() : ",\n  \"gpuAddress\": " + oracle::json_quote(gpu_address))
       << ",\n  \"threads\": " << options.threads << ",\n  \"width\": " << width << ",\n  \"height\": " << height
       << ",\n  \"samples\": " << samples << ",\n  \"repeats\": " << repeats
       << ",\n  \"repeatBitwiseIdentical\": " << (identical ? "true" : "false")
       << ",\n  \"repeatMaxAbsDifference\": " << maximum
       << ",\n  \"renderSeconds\": " << list(seconds, [](double s) { std::ostringstream o; o.precision(6); o << s; return o.str(); })
       << ",\n  \"filmSha256\": " << list(hashes, [](const std::string &h) { return "\"" + h + "\""; })
       << (bake ? ",\n  \"filmComponents\": " + std::to_string(film_components) + bake_json +
                  ",\n  \"filmLayout\": \"float32 little-endian, width*height*filmComponents values of a bake, row 0 at v = 0\""
                : std::string(",\n  \"filmLayout\": \"float32 little-endian RGBA, width*height*4 values, lower-left origin\""))
       << (pass_films.empty() ? std::string() : ",\n  \"passes\": [" + passes_json + "\n  ]")
       << ",\n  \"warnings\": []\n}\n";
  std::ofstream(options.output / "meta.json") << meta.str();
  std::cout << meta.str();
  return 0;
}

}  // namespace

int main(int argc, char **argv) {
  try { return run(argc, argv); }
  catch (const std::exception &error) { std::cerr << "codebrix_cycles_oracle: " << error.what() << "\n"; return 1; }
}
