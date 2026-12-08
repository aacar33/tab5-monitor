#include <Arduino.h>
#include <SD_MMC.h>
#include "mbedtls/sha256.h"

namespace {
constexpr size_t maxPhotoBytes = 1280 * 720 * 2;

bool validPhotoName(const String &name) {
    if (name.length() != 12 || !name.endsWith(".jpg")) return false;
    for (size_t i = 0; i < 8; ++i) {
        const char c = name[i];
        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
    }
    return true;
}

bool streamPhoto(File &photo, size_t size) {
    mbedtls_sha256_context sha;
    mbedtls_sha256_init(&sha);
    bool ok = mbedtls_sha256_starts(&sha, 0) == 0;
    uint8_t block[512], digest[32];
    for (size_t sent = 0; ok && sent < size;) {
        const size_t remaining = size - sent;
        const size_t count = remaining < sizeof(block) ? remaining : sizeof(block);
        ok = photo.read(block, count) == count &&
             mbedtls_sha256_update(&sha, block, count) == 0 &&
             Serial.write(block, count) == count;
        sent += count;
        delay(1);
    }
    ok = ok && mbedtls_sha256_finish(&sha, digest) == 0;
    mbedtls_sha256_free(&sha);
    if (ok) {
        char hex[65];
        for (size_t i = 0; i < sizeof(digest); ++i)
            snprintf(hex + i * 2, 3, "%02x", static_cast<unsigned>(digest[i]));
        Serial.printf("{\"command\":\"GET_PICTURE\",\"status\":\"ok\",\"sha256\":\"%s\"}\n", hex);
    }
    return ok;
}

void photoError(const char *error) {
    Serial.printf("{\"command\":\"GET_PICTURE\",\"status\":\"error\",\"error\":\"%s\"}\n", error);
}
}

void downloadPicture(const String &name) {
    if (!validPhotoName(name)) {
        photoError("BAD_PHOTO_NAME");
        return;
    }
    if (!SD_MMC.begin("/sdcard", false, false)) {
        photoError("SD_MOUNT");
        return;
    }
    const String path = String("/image/") + name;
    File photo = SD_MMC.open(path.c_str(), FILE_READ);
    const size_t size = photo ? photo.size() : 0;
    if (!size || size > maxPhotoBytes || photo.isDirectory()) {
        photoError("PHOTO_UNAVAILABLE");
    } else {
        Serial.printf("{\"command\":\"GET_PICTURE\",\"status\":\"ready\",\"bytes\":%u}\n",
                      static_cast<unsigned>(size));
        // Once binary streaming starts, a missing trailer signals an incomplete transfer.
        streamPhoto(photo, size);
    }
    photo.close();
    SD_MMC.end();
}

void listPictures() {
    if (!SD_MMC.begin("/sdcard", false, false)) {
        Serial.println("{\"command\":\"LIST_PICTURES\",\"status\":\"error\",\"error\":\"SD_MOUNT\"}");
        return;
    }
    unsigned count = 0;
    if (SD_MMC.exists("/image")) {
        File folder = SD_MMC.open("/image", FILE_READ);
        if (!folder || !folder.isDirectory()) {
            Serial.println("{\"command\":\"LIST_PICTURES\",\"status\":\"error\",\"error\":\"SD_DIRECTORY\"}");
            folder.close();
            SD_MMC.end();
            return;
        }
        for (File entry = folder.openNextFile(); entry; entry = folder.openNextFile()) {
            if (!entry.isDirectory() && validPhotoName(entry.name())) {
                Serial.printf("{\"command\":\"LIST_PICTURES\",\"status\":\"entry\",\"name\":\"%s\"}\n",
                              entry.name());
                ++count;
            }
            entry.close();
        }
        folder.close();
    }
    SD_MMC.end();
    Serial.printf("{\"command\":\"LIST_PICTURES\",\"status\":\"done\",\"count\":%u}\n", count);
}
