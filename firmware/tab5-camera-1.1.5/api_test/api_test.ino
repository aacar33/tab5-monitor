
#include <M5Unified.h>
#include <M5UnitUnified.h>
#include <M5UnitUnifiedENV.h>
#include <Wire.h>
#include "build_id.h"
void takePicture(bool serialReply);
void downloadPicture(const String &name);
void listPictures();
void installFirmware(const String &command);

// Tab5 Port A - previously verified hardware configuration
constexpr int SDA_PIN = 53;
constexpr int SCL_PIN = 54;
constexpr uint32_t SERIAL_BAUD = 115200;

constexpr char FIRMWARE_VERSION[] = TAB5_FIRMWARE_VERSION;

m5::unit::UnitUnified units;
m5::unit::UnitCO2 sensor;

bool sensorInitialized = false;
bool measurementAvailable = false;

uint16_t latestCo2 = 0;
float latestTemperature = 0.0f;
float latestHumidity = 0.0f;
uint32_t lastMeasurementMs = 0;

// Serial command input buffer
constexpr size_t COMMAND_BUFFER_SIZE = 100;
char commandBuffer[COMMAND_BUFFER_SIZE];
size_t commandLength = 0;
bool commandOverflow = false;


// --------------------------------------------------
// Display
// --------------------------------------------------

void drawShutter() {
    const int y = M5.Display.height() - 60;
    M5.Display.fillRect(0, y, M5.Display.width(), 60, TFT_DARKGREY);
    M5.Display.setTextColor(TFT_WHITE, TFT_DARKGREY);
    M5.Display.setCursor(15, y + 20);
    M5.Display.print("Take picture");
    M5.Display.setTextColor(TFT_WHITE, TFT_BLACK);
}

void displayWaiting() {
    M5.Display.fillScreen(TFT_BLACK);
    M5.Display.setTextColor(TFT_WHITE, TFT_BLACK);
    M5.Display.setCursor(15, 20);
    M5.Display.println("Tab5 Sensor API v" TAB5_FIRMWARE_VERSION);

    if (!sensorInitialized) {
        M5.Display.println("Sensor initialization failed");
    } else {
        M5.Display.println("Waiting for sensor data...");
    }
    drawShutter();
}

void displayMeasurements() {
    M5.Display.fillScreen(TFT_BLACK);
    M5.Display.setCursor(15, 20);
    M5.Display.setTextColor(TFT_WHITE, TFT_BLACK);

    M5.Display.println("Tab5 Sensor API v" TAB5_FIRMWARE_VERSION);
    M5.Display.println();

    M5.Display.printf("CO2: %u ppm\n", latestCo2);
    M5.Display.printf("Temp: %.2f C\n", latestTemperature);
    M5.Display.printf("Humidity: %.2f %%\n", latestHumidity);
    drawShutter();
}


// --------------------------------------------------
// Sensor updates
// --------------------------------------------------

void updateSensor() {
    if (!sensorInitialized) {
        return;
    }

    units.update();

    if (sensor.updated()) {
        latestCo2 = sensor.co2();
        latestTemperature = sensor.temperature();
        latestHumidity = sensor.humidity();

        lastMeasurementMs = millis();
        measurementAvailable = true;

        displayMeasurements();
    }
}


// --------------------------------------------------
// API responses
// --------------------------------------------------

void sendPing() {
    Serial.println(
        "{\"command\":\"PING\",\"status\":\"ok\"}"
    );
}

void sendInfo() {
    Serial.printf(
        "{\"command\":\"GET_INFO\","
        "\"status\":\"ok\","
        "\"device\":\"M5Stack Tab5\","
        "\"firmware\":\"%s\","
        "\"build_id\":\"" TAB5_BUILD_ID "\",\"protocol\":1,"
        "\"sensor\":\"SCD40\"}\n",
        FIRMWARE_VERSION
    );
}

void sendSensor() {
    if (!sensorInitialized) {
        Serial.println(
            "{\"command\":\"GET_SENSOR\","
            "\"status\":\"error\","
            "\"error\":\"SENSOR_UNAVAILABLE\"}"
        );
        return;
    }

    if (!measurementAvailable) {
        Serial.println(
            "{\"command\":\"GET_SENSOR\","
            "\"status\":\"error\","
            "\"error\":\"SENSOR_NOT_READY\"}"
        );
        return;
    }

    uint32_t ageMs = millis() - lastMeasurementMs;

    Serial.printf(
        "{\"command\":\"GET_SENSOR\","
        "\"status\":\"ok\","
        "\"co2\":%u,"
        "\"temperature\":%.2f,"
        "\"humidity\":%.2f,"
        "\"age_ms\":%lu}\n",
        latestCo2,
        latestTemperature,
        latestHumidity,
        static_cast<unsigned long>(ageMs)
    );
}

void sendSensorStatus() {
    if (!measurementAvailable) {
        Serial.printf(
            "{\"command\":\"GET_SENSOR_STATUS\","
            "\"status\":\"ok\","
            "\"sensor_initialized\":%s,"
            "\"reading_available\":false,"
            "\"age_ms\":null}\n",
            sensorInitialized ? "true" : "false"
        );
        return;
    }

    uint32_t ageMs = millis() - lastMeasurementMs;

    Serial.printf(
        "{\"command\":\"GET_SENSOR_STATUS\","
        "\"status\":\"ok\","
        "\"sensor_initialized\":%s,"
        "\"reading_available\":true,"
        "\"age_ms\":%lu}\n",
        sensorInitialized ? "true" : "false",
        static_cast<unsigned long>(ageMs)
    );
}


// --------------------------------------------------
// Command processing
// --------------------------------------------------

void handleCommand(const String& command) {
    if (command == "PING") {
        sendPing();
    }
    else if (command == "GET_INFO") {
        sendInfo();
    }
    else if (command == "TAKE_PICTURE") {
        takePicture(true);
    }
    else if (command == "LIST_PICTURES") {
        listPictures();
    }
    else if (command.startsWith("GET_PICTURE ")) {
        downloadPicture(command.substring(12));
    }
    else if (command.startsWith("UPDATE ")) {
        installFirmware(command);
    }
    else if (command == "GET_SENSOR") {
        sendSensor();
    }
    else if (command == "GET_SENSOR_STATUS") {
        sendSensorStatus();
    }
    else {
        Serial.println(
            "{\"command\":null,"
            "\"status\":\"error\","
            "\"error\":\"UNKNOWN_COMMAND\"}"
        );
    }
}


// --------------------------------------------------
// Non-blocking serial command reader
// --------------------------------------------------

void processSerialCommands() {
    while (Serial.available() > 0) {
        char incoming = static_cast<char>(Serial.read());

        if (incoming == '\r') {
            continue;
        }

        if (incoming == '\n') {
            if (commandOverflow) {
                Serial.println(
                    "{\"command\":null,"
                    "\"status\":\"error\","
                    "\"error\":\"COMMAND_TOO_LONG\"}"
                );
            }
            else if (commandLength > 0) {
                commandBuffer[commandLength] = '\0';

                String command(commandBuffer);
                command.trim();

                if (command.length() > 0) {
                    handleCommand(command);
                }
            }

            commandLength = 0;
            commandOverflow = false;
            continue;
        }

        if (commandOverflow) {
            continue;
        }

        if (commandLength < COMMAND_BUFFER_SIZE - 1) {
            commandBuffer[commandLength++] = incoming;
        }
        else {
            commandOverflow = true;
        }
    }
}


// --------------------------------------------------
// Arduino setup
// --------------------------------------------------

void setup() {
    Serial.begin(SERIAL_BAUD);

    M5.begin();
    M5.Display.setTextSize(2);

    Wire.end();
    Wire.begin(SDA_PIN, SCL_PIN, 400000U);

    sensorInitialized =
        units.add(sensor, Wire) && units.begin();

    displayWaiting();
}


// --------------------------------------------------
// Arduino main loop
// --------------------------------------------------

void loop() {
    M5.update();

    updateSensor();
    processSerialCommands();
    const auto touch = M5.Touch.getDetail();
    if (touch.wasPressed() && touch.y >= M5.Display.height() - 60) {
        takePicture(false);
    }

    delay(5);
}
