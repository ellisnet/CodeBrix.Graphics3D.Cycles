// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
/* The colour management functions (cycles_host.h "Colour management", PROVISIONAL): built-in and file configurations,
 * their JSON, processor creation with Blender's look semantics, in-place apply on 3 and 4 components with row padding,
 * names that do not exist (CBC_NOT_FOUND with the name in the message), concurrent applies, handle lifetimes, use from
 * a render event callback, and independence from the process-wide configuration of cbc_host_color_config_path: the
 * textured host's films (written before, during and after the colour calls) must equal the image reference of the
 * same configuration bit for bit (host_gate.py compares them).
 * Usage: codebrix_host_color_test CONFIGS TEXTURE_INPUTS OUTPUT
 *   CONFIGS         native/tests/host/configs (a.ocio, b.ocio and display/config.ocio with its luts folder)
 *   TEXTURE_INPUTS  a folder holding input.5.bin (the a.ocio image reference's inputs)
 *   OUTPUT          an existing folder for the films and the malformed configuration */
#define main baseline_lifecycle_main
#include "consumer.c"
#undef main

static char last_message[4096];
static const char *message(void) {
  uint64_t required = 0;
  if (cbc_host_error(last_message, sizeof(last_message), &required) != CBC_OK) last_message[0] = 0;
  return last_message;
}
/* The call returned expected and, for a failure, its message contains each given text. */
static void expect(int status, int expected, const char *first, const char *second, int line) {
  const char *text = message();
  if (status != expected || (first && !strstr(text, first)) || (second && !strstr(text, second))) {
    fprintf(stderr, "Failed at line %d: status %d (expected %d), message: %s\n", line, status, expected, text); exit(1);
  }
}
#define EXPECT(call, expected, first, second) expect((call), (expected), (first), (second), __LINE__)
static int close_to(float actual, float expected) {
  return fabsf(actual - expected) <= 3e-5f + 3e-5f * fabsf(expected);
}

/* JSON through the size-query protocol: NULL with capacity 0, a buffer one byte short (left unchanged), then the copy. */
static char *config_json(CBCColorConfig config) {
  uint64_t required = 0, again = 0;
  REQUIRE(cbc_host_color_config_json(config, NULL, 0, &required) == CBC_SMALL_BUFFER && required > 2);
  char *text = malloc((size_t)required);REQUIRE(text);
  memset(text, 'x', (size_t)required);
  REQUIRE(cbc_host_color_config_json(config, text, required - 1, &again) == CBC_SMALL_BUFFER && again == required);
  REQUIRE(text[0] == 'x' && text[required - 1] == 'x');
  CHECK(cbc_host_color_config_json(config, text, required, &again));
  REQUIRE(again == required && text[required - 1] == 0 && strlen(text) + 1 == required);
  return text;
}
static char *processor_json(CBCColorProcessor processor) {
  uint64_t required = 0;
  REQUIRE(cbc_host_color_processor_json(processor, NULL, 0, &required) == CBC_SMALL_BUFFER && required > 2);
  char *text = malloc((size_t)required);REQUIRE(text);
  CHECK(cbc_host_color_processor_json(processor, text, required, &required));
  return text;
}
static CBCColorProcessor make(CBCColorConfig config, const char *source, const char *display, const char *view, const char *look) {
  CBCColorProcessorConfig settings = {sizeof(settings), 0, {0}, source, display, view, look, 0};
  CBCColorProcessor processor = 0;
  CHECK(cbc_host_color_processor_create(config, &settings, &processor));
  REQUIRE(processor != 0);
  return processor;
}
static int try_make(CBCColorConfig config, const char *source, const char *display, const char *view, const char *look) {
  CBCColorProcessorConfig settings = {sizeof(settings), 0, {0}, source, display, view, look, 0};
  CBCColorProcessor processor = 7;
  const int status = cbc_host_color_processor_create(config, &settings, &processor);
  REQUIRE(status == CBC_OK ? processor != 0 : processor == 0);
  if (status == CBC_OK) CHECK(cbc_host_color_processor_release(processor));
  return status;
}
/* One RGB pixel through a processor. */
static void apply_rgb(CBCColorProcessor processor, float r, float g, float b, float out[3]) {
  out[0] = r; out[1] = g; out[2] = b;
  CHECK(cbc_host_color_processor_apply(processor, out, 3, 1, 1, 3, 3));
}
static void require_rgb(CBCColorProcessor processor, float r, float g, float b, float er, float eg, float eb, int line) {
  float out[3]; apply_rgb(processor, r, g, b, out);
  if (!close_to(out[0], er) || !close_to(out[1], eg) || !close_to(out[2], eb)) {
    fprintf(stderr, "Failed at line %d: (%g, %g, %g) -> (%.9g, %.9g, %.9g), expected (%g, %g, %g)\n",
            line, r, g, b, out[0], out[1], out[2], er, eg, eb); exit(1);
  }
}
#define REQUIRE_RGB(p, r, g, b, er, eg, eb) require_rgb((p), (r), (g), (b), (er), (eg), (eb), __LINE__)

/* A deterministic scene-linear RGBA test image: values from 0 to about 16, alpha from 0 to 1. */
enum { IMAGE_W = 96, IMAGE_H = 64, IMAGE_FLOATS = IMAGE_W * IMAGE_H * 4 };
static void test_image(float *pixels) {
  for (unsigned i = 0; i < IMAGE_W * IMAGE_H; ++i) {
    pixels[i * 4 + 0] = (float)((i * 37u) % 1000u) / 1000.0f * 16.0f;
    pixels[i * 4 + 1] = (float)((i * 101u) % 997u) / 997.0f * 4.0f;
    pixels[i * 4 + 2] = (float)((i * 13u) % 251u) / 251.0f;
    pixels[i * 4 + 3] = (float)(i % 17u) / 16.0f;
  }
}
typedef struct Band { CBCColorProcessor processor; float *pixels; uint64_t floats; uint32_t rows; int status; } Band;
static void *band_worker(void *data) {
  Band *band = data;
  band->status = cbc_host_color_processor_apply(band->processor, band->pixels, band->floats, IMAGE_W, band->rows, 4, IMAGE_W * 4);
  return NULL;
}
enum { THREADS = 8 };
/* Concurrent applies of one processor: whole copies on THREADS threads, then THREADS row bands of one image; both must
 * equal one single-threaded apply bit for bit. */
static unsigned concurrency(CBCColorProcessor processor) {
  static float reference[IMAGE_FLOATS], copies[THREADS][IMAGE_FLOATS], banded[IMAGE_FLOATS];
  test_image(reference);
  CHECK(cbc_host_color_processor_apply(processor, reference, IMAGE_FLOATS, IMAGE_W, IMAGE_H, 4, IMAGE_W * 4));
  Band bands[THREADS]; pthread_t threads[THREADS];
  for (unsigned t = 0; t < THREADS; ++t) {
    test_image(copies[t]);
    bands[t] = (Band){processor, copies[t], IMAGE_FLOATS, IMAGE_H, -1};
    REQUIRE(pthread_create(&threads[t], NULL, band_worker, &bands[t]) == 0);
  }
  for (unsigned t = 0; t < THREADS; ++t) {
    REQUIRE(pthread_join(threads[t], NULL) == 0); CHECK(bands[t].status);
    REQUIRE(memcmp(copies[t], reference, sizeof(reference)) == 0);
  }
  test_image(banded);
  const uint32_t rows = IMAGE_H / THREADS;
  for (unsigned t = 0; t < THREADS; ++t) {
    bands[t] = (Band){processor, banded + (size_t)t * rows * IMAGE_W * 4, (uint64_t)rows * IMAGE_W * 4, rows, -1};
    REQUIRE(pthread_create(&threads[t], NULL, band_worker, &bands[t]) == 0);
  }
  for (unsigned t = 0; t < THREADS; ++t) { REQUIRE(pthread_join(threads[t], NULL) == 0); CHECK(bands[t].status); }
  REQUIRE(memcmp(banded, reference, sizeof(reference)) == 0);
  return 2 * THREADS;
}

/* The textured host of concurrency_consumer.c: its film under a.ocio is the image reference's case 177. */
static const CBCHostConfig cpu_config = {sizeof(CBCHostConfig), CBC_HOST_ABI, CBC_HOST_CPU_REFERENCE, 1, {0}, 0, 0};
static CBCHost textured(const char *inputs) {
  CBCHost host = 0; CHECK(cbc_host_create(&cpu_config, &host));
  CBCNode mesh = 0, material = 0, output = 0; uint64_t count = 0; fixture(host, &mesh);
  CHECK(cbc_host_get_nodes(host, mesh, "used_shaders", &material, 1, &count)); REQUIRE(count == 1);
  CBCNode diffuse = shader_node(host, material, "diffuse_bsdf"), texture = shader_node(host, material, "image_texture");
  CBCNode uv = shader_node(host, material, "uvmap");
  CHECK(cbc_host_shader_output(host, material, &output)); scalar(host, diffuse, "roughness", .3f);
  CHECK(cbc_host_connect(host, uv, "UV", texture, "Vector")); CHECK(cbc_host_connect(host, texture, "Color", diffuse, "Color"));
  CHECK(cbc_host_connect(host, diffuse, "BSDF", output, "Surface"));
  CHECK(cbc_host_set_string(host, texture, "interpolation", "linear")); CHECK(cbc_host_set_string(host, texture, "extension", "periodic"));
  CHECK(cbc_host_set_string(host, texture, "colorspace", "cbc_scaled")); CHECK(cbc_host_set_string(host, texture, "alpha_type", "channel_packed"));
  CBCAttributeConfig attr = {sizeof(attr), CBC_VALUE_POINT2, CBC_ATTR_CORNER, CBC_ATTR_STANDARD, {0}};
  const float coords[] = {-.3f, -.2f, 1.7f, .1f, .1f, 1.4f}; CHECK(cbc_host_attribute_floats(host, mesh, "uv", &attr, coords, 6));
  char path[4096]; REQUIRE(snprintf(path, sizeof(path), "%s/input.5.bin", inputs) > 0);
  unsigned char pixels[7 * 5 * 4]; FILE *file = fopen(path, "rb"); REQUIRE(file);
  REQUIRE(fread(pixels, 1, sizeof(pixels), file) == sizeof(pixels)); REQUIRE(fclose(file) == 0);
  CBCImageConfig config = {sizeof(config), 7, 5, CBC_IMAGE_BYTE4, 0, {0}}; CBCImage image = 0;
  CHECK(cbc_host_image_create(host, &config, pixels, sizeof(pixels), &image));
  CHECK(cbc_host_image_bind(host, texture, image)); CHECK(cbc_host_image_release(host, image)); return host;
}
static void write_film(CBCHost host, const char *out, const char *name) {
  CBCRenderConfig render = {sizeof(render), 32, 24, 8, {0}}; float pixels[FLOAT_COUNT];
  CHECK(cbc_host_render(host, &render, pixels, FLOAT_COUNT));
  char path[4096]; REQUIRE(snprintf(path, sizeof(path), "%s/%s.rgba.bin", out, name) > 0);
  FILE *file = fopen(path, "wb"); REQUIRE(file);
  REQUIRE(fwrite(pixels, sizeof(float), FLOAT_COUNT, file) == FLOAT_COUNT); REQUIRE(fclose(file) == 0);
}
/* Colour calls from a render event callback run (the host's own functions are refused there). */
typedef struct Callback { CBCColorProcessor processor; CBCColorConfig config; int done, apply, json, host_call; float rgb[3]; } Callback;
static int on_event(void *user_data, const CBCEvent *event) {
  Callback *callback = user_data;
  if (callback->done || !event) return 0;
  callback->rgb[0] = .25f; callback->rgb[1] = .375f; callback->rgb[2] = 1.0f;
  callback->apply = cbc_host_color_processor_apply(callback->processor, callback->rgb, 3, 1, 1, 3, 3);
  uint64_t required = 0;
  callback->json = cbc_host_color_config_json(callback->config, NULL, 0, &required);
  uint32_t backend = 0;
  callback->host_call = cbc_host_resolve_backend(CBC_HOST_CPU_REFERENCE, &backend);
  callback->done = 1;
  return 0;
}

int main(int argc, char **argv) {
  REQUIRE(argc == 4);
  const char *configs = argv[1], *inputs = argv[2], *out = argv[3];
  char config_a[4096], config_b[4096], display_path[4096], missing[4096], malformed[4096];
  REQUIRE(snprintf(config_a, sizeof(config_a), "%s/a.ocio", configs) > 0);
  REQUIRE(snprintf(config_b, sizeof(config_b), "%s/b.ocio", configs) > 0);
  REQUIRE(snprintf(display_path, sizeof(display_path), "%s/display/config.ocio", configs) > 0);
  REQUIRE(snprintf(missing, sizeof(missing), "%s/display/missing.ocio", configs) > 0);
  REQUIRE(snprintf(malformed, sizeof(malformed), "%s/malformed.ocio", out) > 0);
  unsigned rejections = 0;

  /* The process-wide configuration (Cycles' texture colour spaces) and a host that renders with it. */
  CHECK(cbc_host_color_config_path(config_a));
  CBCHost host = textured(inputs);
  write_film(host, out, "before");

  /* Built-in configurations: the list, the aliases, an unknown name. */
  uint64_t required = 0;
  REQUIRE(cbc_host_color_builtin_configs_json(NULL, 0, &required) == CBC_SMALL_BUFFER && required > 2);
  char *builtins = malloc((size_t)required); REQUIRE(builtins);
  CHECK(cbc_host_color_builtin_configs_json(builtins, required, &required));
  REQUIRE(strstr(builtins, "\"ocioVersion\":\"2.") && strstr(builtins, "\"default\":\"cg-config-"));
  REQUIRE(strstr(builtins, "\"recommended\":true"));
  free(builtins);
  CBCColorConfig builtin = 0, alias = 0, studio = 0;
  CHECK(cbc_host_color_config_builtin("default", &builtin));
  CHECK(cbc_host_color_config_builtin("ocio://cg-config-latest", &alias));
  CHECK(cbc_host_color_config_builtin("studio-config-latest", &studio));
  REQUIRE(builtin && alias && studio && builtin != alias && alias != studio);
  CBCColorConfig none = 5;
  EXPECT(cbc_host_color_config_builtin("no-such-config", &none), CBC_NOT_FOUND, "\"no-such-config\"", "cg-config-v"); ++rejections;
  REQUIRE(none == 0);
  EXPECT(cbc_host_color_config_builtin("", &none), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_config_builtin("default", NULL), CBC_INVALID, NULL, NULL); ++rejections;
  char *builtin_text = config_json(builtin), *alias_text = config_json(alias);
  REQUIRE(strstr(builtin_text, "\"origin\":\"builtin\"") && strstr(builtin_text, "\"sceneLinear\":\"ACEScg\""));
  REQUIRE(strcmp(builtin_text, alias_text) == 0);
  free(builtin_text); free(alias_text);
  CHECK(cbc_host_color_config_release(alias)); CHECK(cbc_host_color_config_release(studio));

  /* A file configuration: missing and malformed files, then the test configuration and its JSON. */
  CBCColorConfig file = 9;
  EXPECT(cbc_host_color_config_open(missing, &file), CBC_NOT_FOUND, "missing.ocio", NULL); ++rejections;
  REQUIRE(file == 0);
  FILE *bad = fopen(malformed, "wb"); REQUIRE(bad); REQUIRE(fputs("ocio_profile_version: 2\ncolorspaces: [\n", bad) >= 0); REQUIRE(fclose(bad) == 0);
  EXPECT(cbc_host_color_config_open(malformed, &file), CBC_FAILED, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_config_open(NULL, &file), CBC_INVALID, NULL, NULL); ++rejections;
  CHECK(cbc_host_color_config_open(display_path, &file));
  char *text = config_json(file);
  const char *expected_json[] = {
    "\"origin\":\"file\"", "display/config.ocio\"", "\"name\":\"CodeBrix display test configuration\"",
    "\"profileVersion\":\"2.0\"", "\"sceneLinear\":\"lin\"", "\"defaultDisplay\":\"Test\"",
    "{\"name\":\"Test\",\"defaultView\":\"Gamma\",\"views\":[{\"name\":\"Gamma\",\"viewTransform\":\"\",\"colorSpace\":\"gamma\",\"looks\":\"\",\"offeredLooks\":[\"Gamma - Double\"]}",
    "{\"name\":\"Graded\",\"viewTransform\":\"\",\"colorSpace\":\"gamma\",\"looks\":\"+half\",\"offeredLooks\":[\"half\"]}",
    "{\"name\":\"Curve\",\"viewTransform\":\"\",\"colorSpace\":\"curve\",\"looks\":\"\",\"offeredLooks\":[\"half\"]}",
    "{\"name\":\"Other\",\"defaultView\":\"Raw\"",
    "\"looks\":[{\"name\":\"half\",\"processSpace\":\"lin\",\"view\":null},{\"name\":\"Gamma - Double\",\"processSpace\":\"log\",\"view\":\"Gamma\"}]",
    "\"scene_linear\":\"lin\"", "\"colorSpaces\":[\"lin\",\"raw\",\"gamma\",\"log\",\"curve\",\"doubled\"]"};
  for (unsigned i = 0; i < sizeof(expected_json) / sizeof(*expected_json); ++i)
    if (!strstr(text, expected_json[i])) { fprintf(stderr, "Missing %s in %s\n", expected_json[i], text); exit(1); }
  free(text);

  /* Known values: the defaults (scene_linear, the default display and its default view), view looks, explicit looks
   * (which bypass the view's own), a LUT found through search_path, a data view and another source colour space. */
  CBCColorProcessor gamma = make(file, NULL, NULL, NULL, NULL);
  text = processor_json(gamma);
  REQUIRE(strstr(text, "\"source\":\"lin\",\"display\":\"Test\",\"view\":\"Gamma\",\"look\":\"\",\"lookApplied\":false") && strstr(text, "\"isNoOp\":false"));
  free(text);
  REQUIRE_RGB(gamma, .25f, .375f, 1.0f, .5f, .612372436f, 1.0f);
  REQUIRE_RGB(gamma, 4.0f, -1.0f, 0.0f, 2.0f, 0.0f, 0.0f);
  CBCColorProcessor graded = make(file, "", "Test", "Graded", "");
  REQUIRE_RGB(graded, .25f, .375f, 1.0f, .353553391f, .433012702f, .707106781f);
  CBCColorProcessor none_look = make(file, NULL, "Test", "Graded", "None");
  REQUIRE_RGB(none_look, .25f, .375f, 1.0f, .353553391f, .433012702f, .707106781f);
  CBCColorProcessor doubled = make(file, NULL, "Test", "Graded", "Gamma - Double");
  text = processor_json(doubled);
  REQUIRE(strstr(text, "\"look\":\"Gamma - Double\",\"lookApplied\":true,\"lookProcessSpace\":\"log\",\"viewLooks\":\"+half\""));
  free(text);
  REQUIRE_RGB(doubled, .25f, .375f, 1.0f, .707106781f, .866025404f, 1.41421356f);
  CBCColorProcessor half = make(file, "scene_linear", "Test", "Gamma", "half");
  REQUIRE_RGB(half, .25f, .375f, 1.0f, .353553391f, .433012702f, .707106781f);
  CBCColorProcessor curve = make(file, NULL, "Test", "Curve", NULL);
  REQUIRE_RGB(curve, .25f, .375f, 1.0f, .1f, .25f, 1.0f);
  CBCColorProcessor raw = make(file, NULL, "Other", NULL, NULL);
  text = processor_json(raw);
  REQUIRE(strstr(text, "\"view\":\"Raw\"") && strstr(text, "\"isNoOp\":true"));
  free(text);
  REQUIRE_RGB(raw, 4.0f, -1.0f, .125f, 4.0f, -1.0f, .125f);
  CBCColorProcessor source = make(file, "doubled", "Other", "Gamma", NULL);
  REQUIRE_RGB(source, .25f, .375f, 1.0f, .353553391f, .433012702f, .707106781f);
  /* A look with a data view (Raw): as in Blender, the look is applied and the result returned to the source space. */
  CBCColorProcessor raw_look = make(file, NULL, "Test", "Raw", "half");
  REQUIRE_RGB(raw_look, .25f, .375f, 1.0f, .125f, .1875f, .5f);

  /* Names that do not exist name themselves and the valid ones; malformed settings and handles are CBC_INVALID. */
  EXPECT(try_make(file, "nope", NULL, NULL, NULL), CBC_NOT_FOUND, "\"nope\"", "\"doubled\""); ++rejections;
  EXPECT(try_make(file, NULL, "Monitor", NULL, NULL), CBC_NOT_FOUND, "\"Monitor\"", "\"Test\", \"Other\""); ++rejections;
  EXPECT(try_make(file, NULL, "Test", "AgX", NULL), CBC_NOT_FOUND, "\"AgX\"", "\"Gamma\", \"Graded\", \"Curve\", \"Raw\""); ++rejections;
  EXPECT(try_make(file, NULL, "Other", "Curve", NULL), CBC_NOT_FOUND, "\"Curve\"", "\"Raw\", \"Gamma\""); ++rejections;
  EXPECT(try_make(file, NULL, "Test", "Gamma", "Punchy"), CBC_NOT_FOUND, "\"Punchy\"", "\"half\", \"Gamma - Double\""); ++rejections;
  CBCColorProcessorConfig settings = {sizeof(settings), 0, {0}, NULL, NULL, NULL, NULL, 0};
  CBCColorProcessor rejected = 3;
  settings.struct_size = sizeof(settings) - 8;
  EXPECT(cbc_host_color_processor_create(file, &settings, &rejected), CBC_INVALID, NULL, NULL); ++rejections;
  settings.struct_size = sizeof(settings); settings.flags = 1;
  EXPECT(cbc_host_color_processor_create(file, &settings, &rejected), CBC_INVALID, NULL, NULL); ++rejections;
  settings.flags = 0; settings.reserved2 = 1;
  EXPECT(cbc_host_color_processor_create(file, &settings, &rejected), CBC_INVALID, NULL, NULL); ++rejections;
  settings.reserved2 = 0;
  EXPECT(cbc_host_color_processor_create(0, &settings, &rejected), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_processor_create(gamma, &settings, &rejected), CBC_INVALID, NULL, NULL); ++rejections;
  REQUIRE(rejected == 0);

  /* Apply: 3 and 4 components with row padding; padding and alpha are never touched. */
  enum { W = 3, H = 2, STRIDE4 = W * 4 + 5, STRIDE3 = W * 3 + 2 };
  float rgba[STRIDE4 * H], rgb[STRIDE3 * H];
  for (unsigned i = 0; i < STRIDE4 * H; ++i) rgba[i] = -7777.0f;
  for (unsigned i = 0; i < STRIDE3 * H; ++i) rgb[i] = -7777.0f;
  for (unsigned y = 0; y < H; ++y) for (unsigned x = 0; x < W; ++x) {
    const float value = .0625f * (float)(1 + x + y * W);
    for (unsigned c = 0; c < 3; ++c) { rgba[y * STRIDE4 + x * 4 + c] = value * (float)(c + 1); rgb[y * STRIDE3 + x * 3 + c] = value * (float)(c + 1); }
    rgba[y * STRIDE4 + x * 4 + 3] = y ? NAN : .1f * (float)x;
  }
  float rgba_before[STRIDE4 * H]; memcpy(rgba_before, rgba, sizeof(rgba));
  CHECK(cbc_host_color_processor_apply(gamma, rgba, STRIDE4 * H - 5, W, H, 4, STRIDE4));
  CHECK(cbc_host_color_processor_apply(gamma, rgb, STRIDE3 * H - 2, W, H, 3, STRIDE3));
  for (unsigned y = 0; y < H; ++y) {
    for (unsigned x = 0; x < W; ++x) for (unsigned c = 0; c < 3; ++c) {
      const float expected = sqrtf(.0625f * (float)(1 + x + y * W) * (float)(c + 1));
      REQUIRE(close_to(rgba[y * STRIDE4 + x * 4 + c], expected) && close_to(rgb[y * STRIDE3 + x * 3 + c], expected));
      REQUIRE(rgba[y * STRIDE4 + x * 4 + c] == rgb[y * STRIDE3 + x * 3 + c]);
    }
    for (unsigned x = 0; x < W; ++x) REQUIRE(memcmp(&rgba[y * STRIDE4 + x * 4 + 3], &rgba_before[y * STRIDE4 + x * 4 + 3], sizeof(float)) == 0);
    for (unsigned i = W * 4; i < STRIDE4; ++i) REQUIRE(rgba[y * STRIDE4 + i] == -7777.0f);
    for (unsigned i = W * 3; i < STRIDE3; ++i) REQUIRE(rgb[y * STRIDE3 + i] == -7777.0f);
  }
  /* Rejected arguments leave the buffer unchanged. */
  memcpy(rgba_before, rgba, sizeof(rgba));
  EXPECT(cbc_host_color_processor_apply(gamma, rgba, STRIDE4 * H - 6, W, H, 4, STRIDE4), CBC_INVALID, "float_count", NULL); ++rejections;
  EXPECT(cbc_host_color_processor_apply(gamma, rgba, STRIDE4 * H, W, H, 4, W * 4 - 1), CBC_INVALID, "row_stride", NULL); ++rejections;
  EXPECT(cbc_host_color_processor_apply(gamma, rgba, STRIDE4 * H, W, H, 2, STRIDE4), CBC_INVALID, "components", NULL); ++rejections;
  EXPECT(cbc_host_color_processor_apply(gamma, rgba, STRIDE4 * H, 0, H, 4, STRIDE4), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_processor_apply(gamma, NULL, STRIDE4 * H, W, H, 4, STRIDE4), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_processor_apply(file, rgba, STRIDE4 * H, W, H, 4, STRIDE4), CBC_INVALID, NULL, NULL); ++rejections;
  REQUIRE(memcmp(rgba, rgba_before, sizeof(rgba)) == 0);

  /* Concurrency on a heavy processor (the built-in default configuration's default view) and on a LUT. */
  CBCColorProcessor aces = make(builtin, NULL, NULL, NULL, NULL);
  unsigned concurrent = concurrency(aces) + concurrency(curve);

  /* Colour calls from a render event callback, while the host renders; then the host's film again. */
  Callback callback = {gamma, file, 0, -1, -1, -1, {0}};
  CHECK(cbc_host_set_event_callback(host, on_event, &callback));
  write_film(host, out, "during");
  CHECK(cbc_host_set_event_callback(host, NULL, NULL));
  REQUIRE(callback.done && callback.apply == CBC_OK && callback.json == CBC_SMALL_BUFFER && callback.host_call == CBC_NOT_READY);
  REQUIRE(close_to(callback.rgb[0], .5f) && close_to(callback.rgb[1], .612372436f) && close_to(callback.rgb[2], 1.0f));

  /* Independence: a configuration file that the process-wide setting also uses (b.ocio), opened and used while the host
   * lives; then, with colour handles live, the process-wide configuration changes freely once the host is gone. */
  CBCColorConfig b = 0; CHECK(cbc_host_color_config_open(config_b, &b));
  CBCColorProcessor b_raw = make(b, NULL, "sRGB", "Raw", NULL);
  CBCColorProcessor b_scaled = make(b, "cbc_scaled", "sRGB", "Raw", NULL);
  float sample[3], before_change[3], after_change[3];
  apply_rgb(b_raw, .5f, .25f, 2.0f, sample);
  REQUIRE(sample[0] == .5f && sample[1] == .25f && sample[2] == 2.0f);
  apply_rgb(gamma, .3f, .6f, .9f, before_change);
  REQUIRE(cbc_host_color_config_path(config_b) == CBC_NOT_READY);
  write_film(host, out, "during-b-open");
  CHECK(cbc_host_destroy(host));
  CHECK(cbc_host_color_config_path(config_b));
  apply_rgb(gamma, .3f, .6f, .9f, after_change);
  REQUIRE(memcmp(before_change, after_change, sizeof(after_change)) == 0);
  CHECK(cbc_host_color_config_path(config_a));
  host = textured(inputs);
  write_film(host, out, "after");

  /* Lifetimes: a processor outlives its configuration; released handles are CBC_INVALID, never reused. */
  float kept[3]; apply_rgb(curve, .25f, .375f, 1.0f, kept);
  CHECK(cbc_host_color_config_release(file));
  EXPECT(cbc_host_color_config_release(file), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_config_json(file, NULL, 0, &required), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(try_make(file, NULL, NULL, NULL, NULL), CBC_INVALID, NULL, NULL); ++rejections;
  REQUIRE_RGB(curve, .25f, .375f, 1.0f, kept[0], kept[1], kept[2]);
  CBCColorProcessor processors[] = {gamma, graded, none_look, doubled, half, curve, raw, source, raw_look, aces, b_raw, b_scaled};
  for (unsigned i = 0; i < sizeof(processors) / sizeof(*processors); ++i) CHECK(cbc_host_color_processor_release(processors[i]));
  EXPECT(cbc_host_color_processor_release(gamma), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_processor_apply(curve, sample, 3, 1, 1, 3, 3), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_processor_json(curve, NULL, 0, &required), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_processor_release(0), CBC_INVALID, NULL, NULL); ++rejections;
  EXPECT(cbc_host_color_config_release(0), CBC_INVALID, NULL, NULL); ++rejections;
  CHECK(cbc_host_color_config_release(builtin)); CHECK(cbc_host_color_config_release(b));
  /* A host function after the colour calls still succeeds (the shared error buffer is cleared on success). */
  CHECK(cbc_host_destroy(host));
  REQUIRE(message()[0] == 0);
  printf("{\"passed\":true,\"builtinConfigs\":true,\"fileConfig\":true,\"knownValueProcessors\":9,\"rejections\":%u,"
         "\"concurrentApplies\":%u,\"callbackCalls\":true,\"processConfigurationChangedWithLiveColorHandles\":true,"
         "\"films\":[\"before\",\"during\",\"during-b-open\",\"after\"]}\n", rejections, concurrent);
  return 0;
}
