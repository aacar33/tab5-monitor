#include <Arduino.h>
#include <algorithm>
#include "esp_ota_ops.h"
#include "mbedtls/sha256.h"

void installFirmware(const String &command) {
    unsigned long size = 0;
    char hex[65]{}, extra;
    if (sscanf(command.c_str(), "UPDATE %lu %64[0-9a-f]%c", &size, hex, &extra) != 2 ||
        strlen(hex) != 64 || size == 0) {
        Serial.println("{\"command\":\"UPDATE\",\"status\":\"error\",\"error\":\"BAD_HEADER\"}");
        return;
    }
    const auto *slot = esp_ota_get_next_update_partition(nullptr);
    esp_ota_handle_t handle;
    if (!slot || size > slot->size || esp_ota_begin(slot, size, &handle) != ESP_OK) {
        Serial.println("{\"command\":\"UPDATE\",\"status\":\"error\",\"error\":\"OTA_BEGIN\"}");
        return;
    }
    mbedtls_sha256_context sha;
    mbedtls_sha256_init(&sha);
    bool ok = mbedtls_sha256_starts(&sha, 0) == 0;
    Serial.println("{\"command\":\"UPDATE\",\"status\":\"ready\",\"chunk\":1024}");
    uint8_t block[1024], digest[32];
    Serial.setTimeout(5000);
    for (size_t received = 0; ok && received < size;) {
        const size_t count = std::min<size_t>(sizeof(block), size - received);
        ok = Serial.readBytes(block, count) == count &&
             esp_ota_write(handle, block, count) == ESP_OK &&
             mbedtls_sha256_update(&sha, block, count) == 0;
        if (ok) {
            received += count;
            Serial.printf("{\"command\":\"UPDATE\",\"received\":%u}\n", (unsigned)received);
        }
    }
    Serial.setTimeout(1000);
    ok = ok && mbedtls_sha256_finish(&sha, digest) == 0;
    mbedtls_sha256_free(&sha);
    for (size_t i = 0; ok && i < sizeof(digest); ++i) {
        char pair[3];
        snprintf(pair, sizeof(pair), "%02x", digest[i]);
        ok = strncmp(pair, hex + 2*i, 2) == 0;
    }
    if (!ok) esp_ota_abort(handle);
    else ok = esp_ota_end(handle) == ESP_OK && esp_ota_set_boot_partition(slot) == ESP_OK;
    Serial.println(ok ? "{\"command\":\"UPDATE\",\"status\":\"rebooting\"}" :
                        "{\"command\":\"UPDATE\",\"status\":\"error\",\"error\":\"UPDATE_REJECTED\"}");
    Serial.flush();
    delay(200);
    ESP.restart();
}
