#include <M5Unified.h>
#include <SD_MMC.h>
#include <algorithm>
#include "esp_random.h"
#include "esp_cam_ctlr.h"
#include "esp_cam_ctlr_csi.h"
#include "driver/isp_core.h"
#include "driver/jpeg_encode.h"

namespace {
constexpr unsigned width = 1280, height = 720, frameBytes = width * height * 2;
struct sc202cs_reginfo_t { uint16_t reg; uint8_t val; };
constexpr uint16_t SC202CS_REG_END = 0xffff, SC202CS_REG_SLEEP_MODE = 0x0100;
#include "sensor_table.h"

bool sensorWrite(uint16_t reg, uint8_t val) {
    const uint8_t tail[] = {uint8_t(reg), val};
    return M5.In_I2C.writeRegister(0x36, reg >> 8, tail, sizeof(tail), 400000);
}

struct Capture {
    esp_cam_ctlr_handle_t camera = nullptr;
    isp_proc_handle_t isp = nullptr;
    SemaphoreHandle_t done = nullptr;
    uint8_t *pixels = nullptr;
    bool enabled = false, started = false, processing = false, streaming = false;
    ~Capture() {
        if (streaming) sensorWrite(0x0100, 0);
        if (started) esp_cam_ctlr_stop(camera);
        if (enabled) esp_cam_ctlr_disable(camera);
        if (processing) esp_isp_disable(isp);
        if (isp) esp_isp_del_processor(isp);
        if (camera) esp_cam_ctlr_del(camera);
        free(pixels);
        if (done) vSemaphoreDelete(done);
    }
};

bool IRAM_ATTR frameReady(esp_cam_ctlr_handle_t, esp_cam_ctlr_trans_t *trans, void *ctx) {
    auto *c = static_cast<Capture*>(ctx);
    BaseType_t wake = pdFALSE;
    if (trans->buffer == c->pixels && trans->received_size == frameBytes)
        xSemaphoreGiveFromISR(c->done, &wake);
    return wake == pdTRUE;
}

// Sample a grid across the inner three quarters of the RGB565 preview.
unsigned meter(const uint8_t *bytes) {
    const auto *pixels = reinterpret_cast<const uint16_t*>(bytes);
    unsigned sum = 0, samples = 0;
    for (unsigned y = height / 8; y < height * 7 / 8; y += 12) {
        for (unsigned x = width / 8; x < width * 7 / 8; x += 12) {
            const uint16_t p = pixels[y * width + x];
            const unsigned red = ((p >> 11) & 31) * 255 / 31;
            const unsigned green = ((p >> 5) & 63) * 255 / 63;
            const unsigned blue = (p & 31) * 255 / 31;
            sum += (54 * red + 183 * green + 19 * blue) / 256;
            ++samples;
        }
    }
    return sum / samples;
}

struct Exposure {
    unsigned lines = 0x3dc;
    unsigned gain = 1;
    unsigned brightness = 0;
};

bool applyExposure(const Exposure &e) {
    return sensorWrite(0x3e00, (e.lines >> 12) & 15) &&
           sensorWrite(0x3e01, (e.lines >> 4) & 255) &&
           sensorWrite(0x3e02, (e.lines & 15) << 4) &&
           sensorWrite(0x3e09, e.gain - 1);
}

const char *capture(Capture &c, Exposure &e) {
    for (const auto &r : sc202cs_mipi_1lane_24Minput_1280x720_raw8_30fps) {
        if (r.reg == SC202CS_REG_END) break;
        if (!sensorWrite(r.reg, r.val)) return "CAMERA_I2C";
        if (r.reg == 0x0103) delay(10);
    }
    esp_cam_ctlr_csi_config_t cfg{};
    cfg.clk_src = MIPI_CSI_PHY_CLK_SRC_DEFAULT;
    cfg.h_res = width; cfg.v_res = height; cfg.data_lane_num = 1;
    cfg.lane_bit_rate_mbps = 576; cfg.queue_items = 1;
    cfg.input_data_color_type = CAM_CTLR_COLOR_RAW8;
    cfg.output_data_color_type = CAM_CTLR_COLOR_RGB565;
    if (esp_cam_new_csi_ctlr(&cfg, &c.camera) != ESP_OK) return "CSI_INIT";
    esp_isp_processor_cfg_t pipeline{};
    pipeline.clk_src = ISP_CLK_SRC_DEFAULT;
    pipeline.clk_hz = 80000000;
    pipeline.input_data_source = ISP_INPUT_DATA_SOURCE_CSI;
    pipeline.input_data_color_type = ISP_COLOR_RAW8;
    pipeline.output_data_color_type = ISP_COLOR_RGB565;
    pipeline.bayer_order = COLOR_RAW_ELEMENT_ORDER_BGGR;
    pipeline.h_res = width; pipeline.v_res = height;
    if (esp_isp_new_processor(&pipeline, &c.isp) != ESP_OK ||
        esp_isp_enable(c.isp) != ESP_OK) return "ISP_INIT";
    c.processing = true;
    c.done = xSemaphoreCreateBinary();
    c.pixels = static_cast<uint8_t*>(esp_cam_ctlr_alloc_buffer(c.camera, frameBytes,
                                                               MALLOC_CAP_SPIRAM | MALLOC_CAP_DMA));
    if (!c.done || !c.pixels) return "CAMERA_MEMORY";
    esp_cam_ctlr_evt_cbs_t callbacks{};
    callbacks.on_trans_finished = frameReady;
    if (esp_cam_ctlr_register_event_callbacks(c.camera, &callbacks, &c) != ESP_OK ||
        esp_cam_ctlr_enable(c.camera) != ESP_OK) return "CSI_ENABLE";
    c.enabled = true;
    if (esp_cam_ctlr_start(c.camera) != ESP_OK) return "CSI_START";
    c.started = true;
    if (!sensorWrite(0x0100, 1)) return "CAMERA_START";
    c.streaming = true;
    delay(250);
    esp_cam_ctlr_trans_t t{};
    t.buffer = c.pixels; t.buflen = frameBytes;
    // This mode runs at 30 fps, with 1250 lines and a six-line shutter margin.
    constexpr unsigned maxLines = 1244;
    for (unsigned frame = 0; frame < 5; ++frame) {
        if (esp_cam_ctlr_receive(c.camera, &t, 500) != ESP_OK ||
            xSemaphoreTake(c.done, pdMS_TO_TICKS(2500)) != pdTRUE) return "FRAME_TIMEOUT";
        e.brightness = meter(c.pixels);
        if (frame == 4 || (e.brightness >= 85 && e.brightness <= 125)) break;
        const unsigned measured = e.brightness ? e.brightness : 1;
        const unsigned current = e.lines * e.gain;
        const unsigned wanted = constrain(current * 105 / measured, 4U, maxLines * 16U);
        unsigned gain = 1;
        while (wanted > maxLines * gain && gain < 16) gain *= 2;
        const unsigned lines = (wanted + gain / 2) / gain;
        if (lines == e.lines && gain == e.gain) break;
        e.lines = lines;
        e.gain = gain;
        if (!applyExposure(e)) return "CAMERA_EXPOSURE";
        delay(100); // Allow new shutter and gain to take effect before metering again.
    }
    return nullptr;
}

// Estimate white balance from midtones and apply it to the final RGB565 frame.
void whiteBalance(uint8_t *bytes) {
    auto *pixels = reinterpret_cast<uint16_t*>(bytes);
    unsigned red = 0, green = 0, blue = 0, samples = 0;
    for (unsigned y = height / 8; y < height * 7 / 8; y += 12) {
        for (unsigned x = width / 8; x < width * 7 / 8; x += 12) {
            const uint16_t p = pixels[y * width + x];
            const unsigned r = ((p >> 11) & 31) * 255 / 31;
            const unsigned g = ((p >> 5) & 63) * 255 / 63;
            const unsigned b = (p & 31) * 255 / 31;
            if (g < 36 || g > 220 || 4 * r < g || 4 * b < g ||
                4 * r > 5 * g || 4 * b > 5 * g) continue;
            red += r;
            green += g;
            blue += b;
            ++samples;
        }
    }
    if (samples < 100) return;

    // Balance the channels around the measured luminance, using Q8 gains.
    const unsigned target = (54 * red + 183 * green + 19 * blue) / 256;
    const unsigned redGain = constrain(target * 256 / red, 160U, 640U);
    const unsigned greenGain = constrain(target * 256 / green, 160U, 640U);
    const unsigned blueGain = constrain(target * 256 / blue, 160U, 640U);
    for (unsigned i = 0; i < width * height; ++i) {
        const uint16_t p = pixels[i];
        const unsigned r = std::min(31U, (((p >> 11) & 31U) * redGain + 128) / 256);
        const unsigned g = std::min(63U, (((p >> 5) & 63U) * greenGain + 128) / 256);
        const unsigned b = std::min(31U, ((p & 31U) * blueGain + 128) / 256);
        pixels[i] = (r << 11) | (g << 5) | b;
    }
}

const char *saveJpeg(const uint8_t *pixels, char *path, size_t pathSize, uint32_t &bytes) {
    jpeg_encode_engine_cfg_t engineCfg{};
    engineCfg.timeout_ms = 2000;
    jpeg_encoder_handle_t engine = nullptr;
    if (jpeg_new_encoder_engine(&engineCfg, &engine) != ESP_OK) return "JPEG_INIT";
    jpeg_encode_memory_alloc_cfg_t mem{};
    mem.buffer_direction = JPEG_ENC_ALLOC_OUTPUT_BUFFER;
    size_t capacity = 0;
    auto *jpeg = static_cast<uint8_t*>(jpeg_alloc_encoder_mem(frameBytes, &mem, &capacity));
    jpeg_encode_cfg_t cfg{};
    cfg.width = width; cfg.height = height; cfg.src_type = JPEG_ENCODE_IN_FORMAT_RGB565;
    cfg.image_quality = 85; cfg.sub_sample = JPEG_DOWN_SAMPLING_YUV422;
    const bool encoded = jpeg && jpeg_encoder_process(engine, &cfg, pixels, frameBytes,
                                                       jpeg, capacity, &bytes) == ESP_OK && bytes > 0;
    jpeg_del_encoder_engine(engine);
    const char *error = "JPEG_ENCODE";
    if (encoded) {
        char tmp[64];
        do {
            snprintf(path, pathSize, "/image/%08lx.jpg", (unsigned long)esp_random());
            snprintf(tmp, sizeof(tmp), "%s.tmp", path);
        } while (SD_MMC.exists(path) || SD_MMC.exists(tmp));
        File f = SD_MMC.open(tmp, FILE_WRITE);
        bool written = f && f.write(jpeg, bytes) == bytes;
        if (f) { f.flush(); f.close(); }
        File verify = SD_MMC.open(tmp, FILE_READ);
        written = written && verify && verify.size() == bytes;
        verify.close();
        error = written && SD_MMC.rename(tmp, path) ? nullptr : "SD_WRITE";
        if (error) SD_MMC.remove(tmp);
    }
    free(jpeg);
    return error;
}
}

void takePicture(bool serialReply) {
    const char *error = nullptr;
    char path[48]{};
    uint32_t bytes = 0;
    Exposure exposure;
    if (!SD_MMC.begin("/sdcard", false, false)) error = "SD_MOUNT";
    else if (!SD_MMC.exists("/image") && !SD_MMC.mkdir("/image")) error = "SD_DIRECTORY";
    else {
        Capture c;
        error = capture(c, exposure);
        if (!error) {
            whiteBalance(c.pixels);
            error = saveJpeg(c.pixels, path, sizeof(path), bytes);
        }
    }
    SD_MMC.end();
    const int y = M5.Display.height() - 100;
    M5.Display.fillRect(0, y, M5.Display.width(), 40, TFT_BLACK);
    M5.Display.setCursor(15, y + 8);
    M5.Display.printf("%s", error ? error : path);
    if (!serialReply) return;
    if (error) Serial.printf("{\"command\":\"TAKE_PICTURE\",\"status\":\"error\",\"error\":\"%s\"}\n", error);
    else Serial.printf("{\"command\":\"TAKE_PICTURE\",\"status\":\"ok\",\"path\":\"%s\",\"bytes\":%lu,\"width\":%u,\"height\":%u,\"meter\":%u,\"exposure_lines\":%u,\"gain_x\":%u}\n", path, (unsigned long)bytes, width, height, exposure.brightness, exposure.lines, exposure.gain);
}
