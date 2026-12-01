// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
// Colour management for callers (cycles_host.h "Colour management"; ABI.md): OpenColorIO configurations and
// display/view processors that turn scene-linear pixels into display pixels. The module stands apart from the scene
// host: it shares only the thread-local error of cbc_host_error (host_errors.h), keeps its own handles and never reads
// or sets OpenColorIO's process-wide current configuration, which Cycles uses for texture colour spaces
// (cbc_host_color_config_path). It never looks at hosts, so it has no CBC_NOT_READY state.
#include "cycles_host.h"
#include "host_errors.h"
#include <OpenColorIO/OpenColorIO.h>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <exception>
#include <filesystem>
#include <map>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <string>
#include <system_error>
#include <vector>

namespace {
namespace OCIO = OCIO_NAMESPACE;

struct ColorFailure : std::runtime_error {
  int code;
  ColorFailure(int c, const std::string &message) : std::runtime_error(message), code(c) {}
};
void check(bool ok, const char *message, int code = CBC_INVALID) {
  if (!ok) throw ColorFailure(code, message);
}
[[noreturn]] void fail(const std::string &message, int code) { throw ColorFailure(code, message); }

// Every export runs inside this: success clears the calling thread's error, a failure stores its message.
template<class Function> int color_boundary(Function &&function) noexcept {
  try { function(); codebrix_host::set_thread_error(""); return CBC_OK; }
  catch (const ColorFailure &error) { codebrix_host::set_thread_error(error.what()); return error.code; }
  catch (const std::exception &error) { codebrix_host::set_thread_error(error.what()); return CBC_FAILED; }
  catch (...) { codebrix_host::set_thread_error("Unknown native failure"); return CBC_FAILED; }
}

struct ConfigRecord {
  OCIO::ConstConfigRcPtr config;
  std::string origin;    // "file" or "builtin"
  std::string location;  // the absolute file path, or the built-in configuration's name
  std::mutex mutex;      // serializes this configuration's queries and processor creation
};
struct ProcessorRecord {
  OCIO::ConstCPUProcessorRcPtr cpu;  // self-contained: it holds every operator and LUT it applies
  std::string json;
};
struct Registry {
  std::mutex mutex;
  uint64_t next = 1;
  std::map<uint64_t, std::shared_ptr<ConfigRecord>> configs;
  std::map<uint64_t, std::shared_ptr<ProcessorRecord>> processors;
};
// Never destroyed: handles may still be live while static objects are destroyed at process exit.
Registry &registry() {
  static Registry *instance = new Registry;
  return *instance;
}
uint64_t next_handle(Registry &r) {
  check(r.next != UINT64_MAX, "Native colour handle space exhausted", CBC_FAILED);
  return r.next++;
}
std::shared_ptr<ConfigRecord> find_config(CBCColorConfig handle) {
  Registry &r = registry();
  std::lock_guard lock(r.mutex);
  auto found = r.configs.find(handle);
  check(found != r.configs.end(), "Invalid or released colour configuration handle");
  return found->second;
}
std::shared_ptr<ProcessorRecord> find_processor(CBCColorProcessor handle) {
  Registry &r = registry();
  std::lock_guard lock(r.mutex);
  auto found = r.processors.find(handle);
  check(found != r.processors.end(), "Invalid or released colour processor handle");
  return found->second;
}

std::string text(const char *value) { return value ? std::string(value) : std::string(); }
// A caller's name inside a message, cut so the list of valid names after it still fits the error buffer.
std::string in_quotes(const std::string &value) {
  return "\"" + (value.size() > 200 ? value.substr(0, 200) + "..." : value) + "\"";
}
// The valid names for a message, as many as fit the 2,047-byte error buffer with room for the rest of the message.
std::string name_list(const std::vector<std::string> &names) {
  if (names.empty()) return "none";
  std::string list;
  size_t shown = 0;
  for (const std::string &name : names) {
    const std::string item = (shown ? ", " : "") + in_quotes(name);
    if (list.size() + item.size() > 1500) break;
    list += item;
    ++shown;
  }
  if (shown < names.size()) list += " and " + std::to_string(names.size() - shown) + " more";
  return list;
}
void json_string(std::string &out, const std::string &value) {
  out += '"';
  for (unsigned char c : value) {
    if (c == '"' || c == '\\') { out += '\\'; out += char(c); }
    else if (c == '\n') out += "\\n";
    else if (c == '\r') out += "\\r";
    else if (c == '\t') out += "\\t";
    else if (c < 0x20) { char escape[8]; std::snprintf(escape, sizeof(escape), "\\u%04x", unsigned(c)); out += escape; }
    else out += char(c);
  }
  out += '"';
}
void json_string(std::string &out, const char *value) { json_string(out, text(value)); }
void json_names(std::string &out, const std::vector<std::string> &names) {
  out += '[';
  for (size_t i = 0; i < names.size(); ++i) { if (i) out += ','; json_string(out, names[i]); }
  out += ']';
}
void copy_json(const std::string &json, char *target, uint64_t capacity, uint64_t *required) {
  check(required && (!capacity || target), "Invalid text buffer or size pointer");
  *required = json.size() + 1;
  check(capacity >= *required, "Text buffer is too small", CBC_SMALL_BUFFER);
  std::memcpy(target, json.c_str(), size_t(*required));
}

std::vector<std::string> displays(const OCIO::Config &config) {
  std::vector<std::string> names;
  for (int i = 0; i < config.getNumDisplays(); ++i) names.push_back(text(config.getDisplay(i)));
  return names;
}
std::vector<std::string> views(const OCIO::Config &config, const std::string &display) {
  std::vector<std::string> names;
  for (int i = 0; i < config.getNumViews(display.c_str()); ++i) names.push_back(text(config.getView(display.c_str(), i)));
  return names;
}
std::vector<std::string> looks(const OCIO::Config &config) {
  std::vector<std::string> names;
  for (int i = 0; i < config.getNumLooks(); ++i) names.push_back(text(config.getLookNameByIndex(i)));
  return names;
}
std::vector<std::string> color_spaces(const OCIO::Config &config) {
  std::vector<std::string> names;
  for (int i = 0; i < config.getNumColorSpaces(); ++i) names.push_back(text(config.getColorSpaceNameByIndex(i)));
  return names;
}
bool contains(const std::vector<std::string> &names, const std::string &name) {
  for (const std::string &item : names) if (item == name) return true;
  return false;
}
// Blender's convention for looks: a look named "<view> - <name>" belongs to that view; one without " - " to every view.
std::string look_view(const std::string &look) {
  const size_t separator = look.find(" - ");
  return separator == std::string::npos ? std::string() : look.substr(0, separator);
}
// The looks Blender's Color Management panel offers for a view (besides None): the view's own looks when the
// configuration has any, otherwise the looks that belong to no view.
std::vector<std::string> offered_looks(const std::vector<std::string> &all, const std::string &view) {
  std::vector<std::string> own, general;
  for (const std::string &look : all) {
    const std::string owner = look_view(look);
    if (owner == view) own.push_back(look);
    else if (owner.empty()) general.push_back(look);
  }
  return own.empty() ? general : own;
}
std::string scene_linear(const OCIO::Config &config) {
  OCIO::ConstColorSpaceRcPtr space = config.getColorSpace(OCIO::ROLE_SCENE_LINEAR);
  return space ? text(space->getName()) : std::string();
}

std::string config_json(const ConfigRecord &record) {
  const OCIO::Config &config = *record.config;
  std::string out = "{\"origin\":";
  json_string(out, record.origin);
  out += ",\"location\":";
  json_string(out, record.location);
  out += ",\"name\":";
  json_string(out, config.getName());
  out += ",\"description\":";
  json_string(out, config.getDescription());
  out += ",\"profileVersion\":";
  json_string(out, std::to_string(config.getMajorVersion()) + "." + std::to_string(config.getMinorVersion()));
  const std::string linear = scene_linear(config);
  out += ",\"sceneLinear\":";
  if (linear.empty()) out += "null"; else json_string(out, linear);
  out += ",\"defaultDisplay\":";
  json_string(out, config.getDefaultDisplay());
  const std::vector<std::string> all_looks = looks(config);
  out += ",\"displays\":[";
  const std::vector<std::string> display_names = displays(config);
  for (size_t d = 0; d < display_names.size(); ++d) {
    const char *display = display_names[d].c_str();
    out += d ? ",{\"name\":" : "{\"name\":";
    json_string(out, display_names[d]);
    out += ",\"defaultView\":";
    json_string(out, config.getDefaultView(display));
    out += ",\"views\":[";
    const std::vector<std::string> view_names = views(config, display_names[d]);
    for (size_t v = 0; v < view_names.size(); ++v) {
      const char *view = view_names[v].c_str();
      out += v ? ",{\"name\":" : "{\"name\":";
      json_string(out, view_names[v]);
      out += ",\"viewTransform\":";
      json_string(out, config.getDisplayViewTransformName(display, view));
      out += ",\"colorSpace\":";
      json_string(out, config.getDisplayViewColorSpaceName(display, view));
      out += ",\"looks\":";
      json_string(out, config.getDisplayViewLooks(display, view));
      out += ",\"offeredLooks\":";
      json_names(out, offered_looks(all_looks, view_names[v]));
      out += '}';
    }
    out += "]}";
  }
  out += "],\"looks\":[";
  for (size_t i = 0; i < all_looks.size(); ++i) {
    OCIO::ConstLookRcPtr look = config.getLook(all_looks[i].c_str());
    out += i ? ",{\"name\":" : "{\"name\":";
    json_string(out, all_looks[i]);
    out += ",\"processSpace\":";
    json_string(out, look ? look->getProcessSpace() : "");
    out += ",\"view\":";
    const std::string owner = look_view(all_looks[i]);
    if (owner.empty()) out += "null"; else json_string(out, owner);
    out += '}';
  }
  out += "],\"roles\":{";
  for (int i = 0; i < config.getNumRoles(); ++i) {
    if (i) out += ',';
    json_string(out, config.getRoleName(i));
    out += ':';
    json_string(out, config.getRoleColorSpace(i));
  }
  out += "},\"colorSpaces\":";
  json_names(out, color_spaces(config));
  out += '}';
  return out;
}

const std::string uri_prefix = "ocio://";
std::string without_prefix(std::string name) {
  if (name.rfind(uri_prefix, 0) == 0) name.erase(0, uri_prefix.size());
  return name;
}
// A built-in configuration name with the ocio:// prefix removed and the aliases (default, cg-config-latest,
// studio-config-latest) resolved to the configuration they stand for in this OpenColorIO.
std::string builtin_name(const std::string &requested) {
  std::string name = without_prefix(requested);
  if (name == "default" || name == "cg-config-latest" || name == "studio-config-latest")
    name = without_prefix(text(OCIO::ResolveConfigPath((uri_prefix + name).c_str())));
  return name;
}
std::vector<std::string> builtin_names() {
  const OCIO::BuiltinConfigRegistry &builtins = OCIO::BuiltinConfigRegistry::Get();
  std::vector<std::string> names;
  for (size_t i = 0; i < builtins.getNumBuiltinConfigs(); ++i) names.push_back(text(builtins.getBuiltinConfigName(i)));
  return names;
}

CBCColorConfig add_config(OCIO::ConstConfigRcPtr config, const std::string &origin, const std::string &location) {
  auto record = std::make_shared<ConfigRecord>();
  record->config = std::move(config);
  record->origin = origin;
  record->location = location;
  Registry &r = registry();
  std::lock_guard lock(r.mutex);
  const uint64_t handle = next_handle(r);
  r.configs.emplace(handle, std::move(record));
  return handle;
}
std::string utf8(const std::filesystem::path &path) {
  const std::u8string value = path.u8string();
  return std::string(value.begin(), value.end());
}
}

extern "C" int cbc_host_color_config_open(const char *utf8_path, CBCColorConfig *out) {
  if (out) *out = 0;
  return color_boundary([&] {
    check(utf8_path && *utf8_path && out, "A colour configuration path and an output handle are required");
    const std::string requested(utf8_path);
    const std::filesystem::path path(std::u8string(requested.begin(), requested.end()));
    std::error_code error;
    if (!std::filesystem::is_regular_file(path, error)) fail("Colour configuration file not found: " + in_quotes(requested), CBC_NOT_FOUND);
    std::filesystem::path absolute = std::filesystem::absolute(path, error);
    if (error) absolute = path;
    OCIO::ConstConfigRcPtr config = OCIO::Config::CreateFromFile(requested.c_str());
    config->validate();
    *out = add_config(std::move(config), "file", utf8(absolute.lexically_normal()));
  });
}

extern "C" int cbc_host_color_config_builtin(const char *utf8_name, CBCColorConfig *out) {
  if (out) *out = 0;
  return color_boundary([&] {
    check(utf8_name && *utf8_name && out, "A built-in colour configuration name and an output handle are required");
    const std::string name = builtin_name(utf8_name);
    const std::vector<std::string> names = builtin_names();
    if (!contains(names, name))
      fail("Unknown built-in colour configuration " + in_quotes(utf8_name) + "; the built-in configurations are default, "
           "cg-config-latest, studio-config-latest, " + name_list(names), CBC_NOT_FOUND);
    OCIO::ConstConfigRcPtr config = OCIO::Config::CreateFromBuiltinConfig(name.c_str());
    config->validate();
    *out = add_config(std::move(config), "builtin", name);
  });
}

extern "C" int cbc_host_color_builtin_configs_json(char *json, uint64_t capacity, uint64_t *required) {
  return color_boundary([&] {
    const OCIO::BuiltinConfigRegistry &builtins = OCIO::BuiltinConfigRegistry::Get();
    std::string out = "{\"ocioVersion\":";
    json_string(out, OCIO::GetVersion());
    out += ",\"default\":";
    json_string(out, builtin_name("default"));
    out += ",\"configs\":[";
    for (size_t i = 0; i < builtins.getNumBuiltinConfigs(); ++i) {
      out += i ? ",{\"name\":" : "{\"name\":";
      json_string(out, builtins.getBuiltinConfigName(i));
      out += ",\"uiName\":";
      json_string(out, builtins.getBuiltinConfigUIName(i));
      out += builtins.isBuiltinConfigRecommended(i) ? ",\"recommended\":true}" : ",\"recommended\":false}";
    }
    out += "]}";
    copy_json(out, json, capacity, required);
  });
}

extern "C" int cbc_host_color_config_json(CBCColorConfig handle, char *json, uint64_t capacity, uint64_t *required) {
  return color_boundary([&] {
    std::shared_ptr<ConfigRecord> record = find_config(handle);
    std::string out;
    {
      std::lock_guard lock(record->mutex);
      out = config_json(*record);
    }
    copy_json(out, json, capacity, required);
  });
}

extern "C" int cbc_host_color_config_release(CBCColorConfig handle) {
  return color_boundary([&] {
    std::shared_ptr<ConfigRecord> record;
    {
      Registry &r = registry();
      std::lock_guard lock(r.mutex);
      auto found = r.configs.find(handle);
      check(found != r.configs.end(), "Invalid or released colour configuration handle");
      record = std::move(found->second);
      r.configs.erase(found);
    }
    // The configuration is freed here, outside the registry lock, unless another call still uses it.
  });
}

extern "C" int cbc_host_color_processor_create(CBCColorConfig handle, const CBCColorProcessorConfig *settings,
                                               CBCColorProcessor *out) {
  if (out) *out = 0;
  return color_boundary([&] {
    static_assert(sizeof(void *) != 8 || sizeof(CBCColorProcessorConfig) == 56, "CBCColorProcessorConfig layout");
    check(settings && out && settings->struct_size == sizeof(*settings), "Invalid colour processor configuration");
    check(settings->flags == 0 && settings->reserved[0] == 0 && settings->reserved[1] == 0 && settings->reserved2 == 0,
          "Unknown colour processor flags");
    std::shared_ptr<ConfigRecord> record = find_config(handle);
    auto processor = std::make_shared<ProcessorRecord>();
    {
      std::lock_guard lock(record->mutex);
      const OCIO::ConstConfigRcPtr &config = record->config;
      std::string source = text(settings->source);
      if (source.empty()) {
        source = scene_linear(*config);
        if (source.empty()) fail("The colour configuration has no scene_linear role: name the source colour space", CBC_NOT_FOUND);
      }
      else if (!config->getColorSpace(source.c_str())) {
        fail("Unknown colour space " + in_quotes(source) + "; the configuration's colour spaces are " +
             name_list(color_spaces(*config)), CBC_NOT_FOUND);
      }
      const std::vector<std::string> display_names = displays(*config);
      std::string display = text(settings->display);
      if (display.empty()) display = text(config->getDefaultDisplay());
      if (!contains(display_names, display))
        fail((settings->display && *settings->display ? "Unknown display " + in_quotes(display)
                                                      : std::string("The colour configuration has no default display")) +
             "; the configuration's displays are " + name_list(display_names), CBC_NOT_FOUND);
      const std::vector<std::string> view_names = views(*config, display);
      std::string view = text(settings->view);
      if (view.empty()) view = text(config->getDefaultView(display.c_str()));
      if (!contains(view_names, view))
        fail((settings->view && *settings->view ? "Unknown view " + in_quotes(view) + " of display " + in_quotes(display)
                                                : "The display " + in_quotes(display) + " has no default view") +
             "; its views are " + name_list(view_names), CBC_NOT_FOUND);
      std::string look = text(settings->look);
      if (look == "None" && !config->getLook("None")) look.clear();
      if (!look.empty() && !config->getLook(look.c_str()))
        fail("Unknown look " + in_quotes(look) + "; the configuration's looks are " + name_list(looks(*config)) +
             " (or none)", CBC_NOT_FOUND);

      // Blender's display transform (its OCIO display processor for image output, at exposure 0, gamma 1 and no white
      // balance or curves): a look goes from the source to the look's result colour space through a LookTransform,
      // and the display/view transform that follows bypasses the view's own looks. For a view whose colour space is
      // data (Raw) the LookTransform returns to the source colour space. A look without a result colour space (an
      // empty process space) is dropped and the view's own looks apply, as without a look.
      OCIO::GroupTransformRcPtr group = OCIO::GroupTransform::Create();
      std::string input = source, look_space;
      bool use_look = !look.empty();
      if (use_look) {
        look_space = text(OCIO::LookTransform::GetLooksResultColorSpace(config, config->getCurrentContext(), look.c_str()));
        if (!look_space.empty()) {
          OCIO::ConstColorSpaceRcPtr view_space =
              config->getColorSpace(config->getDisplayViewColorSpaceName(display.c_str(), view.c_str()));
          const bool data_view = view_space && view_space->isData();
          OCIO::LookTransformRcPtr transform = OCIO::LookTransform::Create();
          transform->setSrc(input.c_str());
          transform->setDst(data_view ? input.c_str() : look_space.c_str());
          transform->setLooks(look.c_str());
          group->appendTransform(transform);
          if (!data_view) input = look_space;
        }
        else use_look = false;
      }
      OCIO::DisplayViewTransformRcPtr display_view = OCIO::DisplayViewTransform::Create();
      display_view->setSrc(input.c_str());
      display_view->setLooksBypass(use_look);
      display_view->setView(view.c_str());
      display_view->setDisplay(display.c_str());
      group->appendTransform(display_view);
      processor->cpu = config->getProcessor(group)->getDefaultCPUProcessor();

      std::string &out_json = processor->json;
      out_json = "{\"source\":";
      json_string(out_json, source);
      out_json += ",\"display\":";
      json_string(out_json, display);
      out_json += ",\"view\":";
      json_string(out_json, view);
      out_json += ",\"look\":";
      json_string(out_json, look);
      out_json += use_look ? ",\"lookApplied\":true" : ",\"lookApplied\":false";
      out_json += ",\"lookProcessSpace\":";
      json_string(out_json, look_space);
      out_json += ",\"viewLooks\":";
      json_string(out_json, config->getDisplayViewLooks(display.c_str(), view.c_str()));
      out_json += processor->cpu->isNoOp() ? ",\"isNoOp\":true" : ",\"isNoOp\":false";
      out_json += processor->cpu->hasChannelCrosstalk() ? ",\"hasChannelCrosstalk\":true" : ",\"hasChannelCrosstalk\":false";
      out_json += ",\"cacheId\":";
      json_string(out_json, processor->cpu->getCacheID());
      out_json += '}';
    }
    Registry &r = registry();
    std::lock_guard lock(r.mutex);
    const uint64_t id = next_handle(r);
    r.processors.emplace(id, std::move(processor));
    *out = id;
  });
}

extern "C" int cbc_host_color_processor_json(CBCColorProcessor handle, char *json, uint64_t capacity, uint64_t *required) {
  return color_boundary([&] { copy_json(find_processor(handle)->json, json, capacity, required); });
}

extern "C" int cbc_host_color_processor_apply(CBCColorProcessor handle, float *pixels, uint64_t float_count, uint32_t width,
                                              uint32_t height, uint32_t components, uint64_t row_stride) {
  return color_boundary([&] {
    check(pixels, "Missing pixel buffer");
    check(components == 3 || components == 4, "components must be 3 (RGB) or 4 (RGBA)");
    check(width >= 1 && height >= 1 && width <= uint32_t(INT32_MAX) && height <= uint32_t(INT32_MAX),
          "width and height must be 1 to 2147483647");
    const uint64_t row = uint64_t(width) * components;
    check(row_stride >= row, "row_stride must be at least width * components");
    const uint64_t limit = uint64_t(PTRDIFF_MAX) / sizeof(float);
    check(row_stride <= limit && (height == 1 || row_stride <= (limit - row) / (height - 1)), "The image is too large");
    const uint64_t needed = uint64_t(height - 1) * row_stride + row;
    check(float_count >= needed, "float_count is smaller than the image ((height - 1) * row_stride + width * components)");
    std::shared_ptr<ProcessorRecord> processor = find_processor(handle);
    // Three channels with the pixel stride: OpenColorIO reads and writes red, green and blue only, so a fourth
    // component (alpha) is never touched. CPUProcessor::apply is const and keeps its scanline buffers per call, so
    // concurrent calls on one processor are safe.
    OCIO::PackedImageDesc image(pixels, long(width), long(height), 3, OCIO::BIT_DEPTH_F32, ptrdiff_t(sizeof(float)),
                                ptrdiff_t(components * sizeof(float)), ptrdiff_t(row_stride * sizeof(float)));
    processor->cpu->apply(image);
  });
}

extern "C" int cbc_host_color_processor_release(CBCColorProcessor handle) {
  return color_boundary([&] {
    std::shared_ptr<ProcessorRecord> record;
    {
      Registry &r = registry();
      std::lock_guard lock(r.mutex);
      auto found = r.processors.find(handle);
      check(found != r.processors.end(), "Invalid or released colour processor handle");
      record = std::move(found->second);
      r.processors.erase(found);
    }
    // Freed here, outside the registry lock, unless an apply on another thread still holds it.
  });
}
