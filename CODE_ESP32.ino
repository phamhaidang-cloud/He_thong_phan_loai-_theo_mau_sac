#include <WiFi.h>
#include <Wire.h>
#include <ESP32Servo.h>
#include <Preferences.h>

// ESP32 DevKit V1 - SCH_Schematic1_2026-11-17.pdf
const int SENSOR1 = 35, SENSOR2 = 34, SENSOR3 = 39; // IR3 at conveyor entrance
const int SERVO1 = 25, SERVO2 = 26, STEP_PIN = 18, DIR_PIN = 17, EN_PIN = 19, MS1 = 32, MS2 = 33;
const int START_PIN = 27, STOP_PIN = 14, SLOW_PIN = 13, FAST_PIN = 23;
const int SDA_PIN = 21, SCL_PIN = 22;
const int ACTIVE = HIGH, ENTRY_ACTIVE = HIGH; // change separately if IR is active LOW
const int HOME = 175, PUSH = 5;
const uint32_t SERIAL_BAUD = 9600, TELEM_MS = 250;
// ms: SLOW1,SLOW2,MEDIUM1,MEDIUM2,FAST1,FAST2,push,return,ignore1,ignore2.
// Initial values are commissioning presets, not measured timings.
struct Timing {
  uint32_t v[10];
} timing = {{500, 500, 300, 300, 150, 150, 600, 600, 800, 800}};
// Explicit declarations for functions using the custom Timing type.
bool timingValid(const Timing& t);
bool readTimingKey(const char* key, Timing& t);
bool parseTiming(const String& c, Timing& t);
Preferences prefs;
bool prefsReady = false;

bool timingValid(const Timing& t) {
  for (int i = 0; i < 10; i++) {
    uint32_t lo = (i == 6 || i == 7) ? 500 : 0;
    if (t.v[i] < lo || t.v[i] > 5000) {
      return false;
    }
  }
  return true;
}

// V3 changes the meaning of the lock timer: count from actual PUSH, not release.
// Migrate V2 once, preserving the six delays and the two servo times.
bool readTimingKey(const char* key, Timing& t) {
  return prefs.getBytesLength(key) == sizeof(t) &&
         prefs.getBytes(key, &t, sizeof(t)) == sizeof(t) &&
         timingValid(t);
}

void loadTiming() {
  prefsReady = prefs.begin("sorttiming", false);
  if (!prefsReady) {
    return;
  }
  Timing t;
  if (readTimingKey("v2", t)) {
    timing = t;
    return;
  }
  if (readTimingKey("v1", t)) {
    t.v[8] = 800;
    t.v[9] = 800;
    timing = t;
  }
  if (prefs.putBytes("v2", &timing, sizeof(timing)) != sizeof(timing)) {
    Serial.println("WARN:CFG_MIGRATION_SAVE_FAILED");
  }
}

const uint32_t SPEED_HZ[] = {600, 1200, 1800};
const char* SPEED_NAMES[] = {"SLOW", "MEDIUM", "FAST"};
const char* SSID = "ESP32_ColorSort", *PASSWORD = "12345678";
const uint8_t AS5600_ADDRESS = 0x36;
// INA219: A0/A1 low = 0x40; A0 high, A1 low = 0x41.
// R100 = 0.100 ohm. Verify the actual resistor on EACH module.
const uint8_t INA_ADDRESS[2] = {0x40, 0x41};
const float INA_SHUNT_OHM[2] = {0.100f, 0.100f};
const uint32_t INA_SLOT_MS = 25, INA_RETRY_MS = 1000, INA_FRESH_MS = 250;

struct InaSample {
  bool configured = false, valid = false, attempted = false;
  uint32_t lastTry = 0, lastGood = 0;
  float currentMa = 0, busV = 0, peakMa = 0;
};

InaSample ina[2];
uint8_t inaNext = 0;
uint32_t inaLastSlot = 0;
// Set actual roller diameter and roller turns per AS5600 shaft turn after measuring.
const float ROLLER_DIAMETER_MM = 0.0f, ROLLER_REV_PER_SENSOR_REV = 1.0f;
WiFiServer server(5000);
WiFiClient client;
Servo servo1, servo2;
bool running = false, locked = false, wifiStarted = false, pwmReady = false;
bool stopResetPending = false, stopPressHandled = false;
uint8_t speedMode = 1;
bool switchValid = false;
uint32_t stepHz = SPEED_HZ[1], entered = 0, classified = 0, droppedUnclassified = 0, resetEpoch = 0;
uint8_t q0 = 0;

struct Queue {
  char data[32];
  uint8_t head = 0, count = 0;
  bool put(char c) {
    if (count == 32) {
      return false;
    }
    data[(head + count) % 32] = c;
    count++;
    return true;
  }
  char peek() const {
    return count ? data[head] : 0;
  }
  char pop() {
    if (!count) {
      return 0;
    }
    char c = data[head];
    head = (head + 1) % 32;
    count--;
    return c;
  }
  void clear() {
    head = count = 0;
  }
  String contents() const {
    if (!count) {
      return "-";
    }
    String s;
    s.reserve(count);
    for (uint8_t i = 0; i < count; i++) {
      s += data[(head + i) % 32];
    }
    return s;
  }
} q1, q2;

struct Debounce {
  int stable = HIGH, raw = HIGH;
  uint32_t changed = 0;
  void begin(int pin) {
    stable = raw = digitalRead(pin);
    changed = millis();
  }
  bool edge(int pin, int active, uint32_t ms = 15) {
    int v = digitalRead(pin);
    uint32_t now = millis();
    if (v != raw) {
      raw = v;
      changed = now;
    }
    if (raw != stable && now - changed >= ms) {
      stable = raw;
      return stable == active;
    }
    return false;
  }
} s1, s2, s3, startBtn, stopBtn, slowSw, fastSw;

// Independent sensor gates: start ONLY when the matching servo receives PUSH.
// A gate opens after the configured interval and a confirmed clear input.
// It does not wait for the entire servo cycle; other sensors are never blocked.
struct PushSensorGate {
  bool blocked = false;
  uint32_t startedAt = 0, duration = 0;
  void begin(uint32_t now, uint32_t ignoreMs) {
    startedAt = now;
    duration = ignoreMs;
    blocked = ignoreMs != 0;
  }
  bool accept(bool edge, const Debounce& sensor, int active, uint32_t now) {
    if (!blocked) {
      return edge;
    }
    if (now - startedAt >= duration && sensor.stable != active && sensor.raw != active) {
      blocked = false;
    }
    // Never turn an edge that occurred during the lock into a new FIFO item.
    return false;
  }
} gate1, gate2;

// 0 idle, 1 push, 2 return, 3 waiting for configured delay.
struct Actuator {
  Servo* motor;
  uint8_t phase;
  uint32_t since;
  char color;
  uint32_t waitMs;
};

Actuator a1 = {&servo1, 0, 0, 0, 0}, a2 = {&servo2, 0, 0, 0, 0};
// Explicit declarations prevent Arduino sketch preprocessing from placing
// prototypes before the definition of Actuator.
void cancelPending(Actuator& a);
void startPush(Actuator& a, char c);
void updatePush(Actuator& a);
char activeCode(const Actuator& a);
String rx;
bool discardLine = false;
uint32_t asLastSample = 0, asPrevTime = 0, asWindowTime = 0;
int asRaw = 0, asPrev = 0;
int32_t asDelta = 0;
float rpm = 0;
bool asBaseline = false, asValid = false;
uint32_t telemLast = 0;

void reply(const String& s) {
  Serial.println(s);
  if (client && client.connected()) {
    client.println(s);
  }
}

void belt(bool on) {
  running = on;
  if (on) {
    digitalWrite(EN_PIN, LOW);
    if (!ledcWriteTone(STEP_PIN, stepHz)) {
      running = false;
      digitalWrite(EN_PIN, HIGH);
    }
  } else {
    if (pwmReady) {
      ledcWriteTone(STEP_PIN, 0);
    }
    digitalWrite(EN_PIN, HIGH);
  }
}

void cancelPending(Actuator& a) {
  if (a.phase == 3) {
    a.phase = 0;
    a.color = 0;
  }
}

void fault(const char* reason) {
  belt(false);
  cancelPending(a1);
  cancelPending(a2);
  locked = true;
  stopResetPending = false;
  reply(String("ERR:") + reason);
  reply("STATE:STOP");
}

void startPush(Actuator& a, char c) {
  uint32_t now = millis();
  a.phase = 3;
  a.since = now;
  a.color = c;
  a.waitMs = timing.v[2 * speedMode + (a.motor == &servo1 ? 0 : 1)];
}

void updatePush(Actuator& a) {
  uint32_t now = millis();
  if (a.phase == 3) {
    if (!running) {
      cancelPending(a);
      return;
    }
    if (now - a.since < a.waitMs) {
      return;
    }
    if (a.motor == &servo1) {
      gate1.begin(now, timing.v[8]);
    } else {
      gate2.begin(now, timing.v[9]);
    }
    a.motor->write(PUSH);
    a.phase = 1;
    a.since = now;
    reply(a.motor == &servo1 ? "PUSH:1" : "PUSH:2");
    return;
  }
  if (a.phase == 1 && now - a.since >= timing.v[6]) {
    a.motor->write(HOME);
    a.phase = 2;
    a.since = now;
  } else if (a.phase == 2 && now - a.since >= timing.v[7]) {
    a.phase = 0;
    if (a.color) {
      reply(String("DONE:") + a.color);
    }
    a.color = 0;
  }
}

char activeCode(const Actuator& a) {
  return a.phase ? (a.color ? a.color : 'T') : '-';
}

// Register access uses the existing Wire bus and its bounded timeout.
// Read raw shunt and bus registers; no library calibration register required.
bool inaWriteConfig(uint8_t addr) {
  Wire.beginTransmission(addr);
  Wire.write((uint8_t)0x00);
  Wire.write((uint8_t)0x39);
  Wire.write((uint8_t)0x9F);
  return Wire.endTransmission() == 0;
}

bool inaReadReg(uint8_t addr, uint8_t reg, uint16_t& value) {
  Wire.beginTransmission(addr);
  Wire.write(reg);
  if (Wire.endTransmission(false) != 0) {
    return false;
  }
  if (Wire.requestFrom(addr, (uint8_t)2) != 2) {
    return false;
  }
  int hi = Wire.read(), lo = Wire.read();
  if (hi < 0 || lo < 0) {
    return false;
  }
  value = ((uint16_t)hi << 8) | (uint16_t)lo;
  return true;
}

void readIna219() {
  uint32_t now = millis();
  if (now - inaLastSlot < INA_SLOT_MS) {
    return;
  }
  inaLastSlot = now;
  uint8_t k = inaNext;
  inaNext ^= 1;
  InaSample& a = ina[k];
  uint8_t addr = INA_ADDRESS[k];
  if (!a.configured) {
    if (a.attempted && now - a.lastTry < INA_RETRY_MS) {
      return;
    }
    a.attempted = true;
    a.lastTry = now;
    a.configured = inaWriteConfig(addr);
    a.valid = false;
    return; // conversion completes before the next slot for this channel
  }
  uint16_t shunt = 0, bus = 0;
  if (!inaReadReg(addr, 0x01, shunt) || !inaReadReg(addr, 0x02, bus)) {
    a.configured = false;
    a.valid = false;
    a.peakMa = 0;
    a.lastTry = now;
    return;
  }
  int32_t raw = shunt >= 0x8000 ? (int32_t)shunt - 65536 : (int32_t)shunt;
  // Saturated shunt or bus outside INA219 operating range: not a valid measurement.
  float voltage = (bus >> 3) * 0.004f;
  if (raw >= 32000 || raw <= -32000 || voltage > 26.0f) {
    a.valid = false;
    a.peakMa = 0;
    return;
  }
  a.currentMa = raw * 0.01f / INA_SHUNT_OHM[k];
  a.busV = voltage;
  a.peakMa = max(a.peakMa, fabsf(a.currentMa));
  a.lastGood = millis();
  a.valid = true;
}

bool inaFresh(uint8_t k) {
  return ina[k].valid && millis() - ina[k].lastGood <= INA_FRESH_MS;
}

void sendTelemetry() {
  String f;
  f.reserve(560);
  f = String("TELEM:IR1=") + s1.stable + ",IR2=" + s2.stable + ",IR3=" + s3.stable;
  f += String(",Q0=") + (unsigned int)q0 + ",IN=" + entered + ",CLASSIFIED=" + classified + ",DROP0=" + droppedUnclassified + ",RST=" + resetEpoch;
  f += String(",Q1=") + (unsigned int)q1.count + ",Q2=" + (unsigned int)q2.count + ",Q1C=" + q1.contents() + ",Q2C=" + q2.contents();
  f += String(",A1=") + activeCode(a1) + ",A2=" + activeCode(a2) + ",RUN=" + (running ? 1 : 0) + ",LOCK=" + (locked ? 1 : 0);
  f += String(",G1=") + (gate1.blocked ? 1 : 0) + ",G2=" + (gate2.blocked ? 1 : 0) + ",P1=" + (unsigned int)a1.phase + ",P2=" + (unsigned int)a2.phase;
  f += String(",SPD=") + (switchValid ? SPEED_NAMES[speedMode] : "INVALID") + ",HZ=" + stepHz + ",START=" + (startBtn.stable == LOW ? 1 : 0) + ",STOP=" + (stopBtn.stable == LOW ? 1 : 0);
  f += String(",ASOK=") + (asValid ? 1 : 0) + ",S1=" + (a1.phase == 1 ? PUSH : HOME) + ",S2=" + (a2.phase == 1 ? PUSH : HOME);
  if (asValid) {
    f += String(",RAW=") + asRaw + ",ANGLE_DEG=" + String(asRaw * 360.0f / 4096.0f, 2) + ",RPM=" + String(rpm, 2);
    if (ROLLER_DIAMETER_MM > 0) {
      f += String(",M_MIN=") + String(rpm * ROLLER_REV_PER_SENSOR_REV * PI * ROLLER_DIAMETER_MM / 1000.0f, 3);
    }
  }
  bool ina1ok = inaFresh(0), ina2ok = inaFresh(1);
  f += String(",INA1OK=") + (ina1ok ? 1 : 0) + ",INA2OK=" + (ina2ok ? 1 : 0);
  if (ina1ok) {
    f += String(",I1=") + String(ina[0].currentMa, 2) + ",V1=" + String(ina[0].busV, 3) + ",PK1=" + String(ina[0].peakMa, 2);
  }
  if (ina2ok) {
    f += String(",I2=") + String(ina[1].currentMa, 2) + ",V2=" + String(ina[1].busV, 3) + ",PK2=" + String(ina[1].peakMa, 2);
  }
  if (client && client.connected()) {
    client.println(f);
    if (ina1ok) {
      ina[0].peakMa = 0;
    }
    if (ina2ok) {
      ina[1].peakMa = 0;
    }
  }
  // Serial is 9600 baud; keep the debug stream short so it cannot throttle sensor polling.
  static uint32_t debugLast = 0;
  if (millis() - debugLast >= 1000) {
    debugLast = millis();
    char b[112];
    int n = snprintf(b, sizeof(b), "TELEM:IR1=%d IR2=%d IR3=%d Q0=%u Q1=%u Q2=%u SPD=%s RPM=%.1f ASOK=%d\n", s1.stable, s2.stable, s3.stable, (unsigned)q0, (unsigned)q1.count, (unsigned)q2.count, switchValid ? SPEED_NAMES[speedMode] : "INVALID", asValid ? rpm : 0.0, asValid);
    if (n > 0 && n < (int)sizeof(b) && Serial.availableForWrite() >= n) {
      Serial.write((const uint8_t*)b, n);
    }
  }
  telemLast = millis();
}

// Preserve lifetime/session totals. Only unfinished queue entries are discarded.
void discardWaiting() {
  droppedUnclassified += q0;
  q0 = 0;
  q1.clear();
  q2.clear();
}

void finishStopReset() {
  if (!stopResetPending || a1.phase || a2.phase) {
    return;
  }
  stopResetPending = false;
  locked = false;
  resetEpoch++;
  reply("ACK:STOP_RESET");
  sendTelemetry();
}

void requestStopReset() {
  belt(false);
  reply("STATE:STOP");
  cancelPending(a1);
  cancelPending(a2);
  if (stopResetPending) {
    return;
  }
  discardWaiting();
  locked = true;
  stopResetPending = true;
  // Let an already-started pusher finish. Its DONE must precede the reset ACK.
  if (a1.phase || a2.phase) {
    reply("WARN:STOP_RESET_WAIT_SERVO");
    sendTelemetry();
  } else {
    finishStopReset();
  }
}

void startBelt() {
  if (stopResetPending || a1.phase || a2.phase) {
    reply("WARN:SERVO_RETURNING");
    return;
  }
  if (locked) {
    reply("WARN:PRESS_STOP_TO_CLEAR_FAULT");
    return;
  }
  if (!client || !client.connected()) {
    reply("WARN:NO_HMI");
    return;
  }
  if (stopBtn.stable == LOW || digitalRead(STOP_PIN) == LOW) {
    return;
  }
  if (!switchValid || !pwmReady) {
    reply("ERR:SPEED_OR_PWM_INVALID");
    return;
  }
  belt(true);
  if (running) {
    reply("STATE:RUN");
  } else {
    fault("PWM_FAILED");
  }
}

void readControls() {
  stopBtn.edge(STOP_PIN, LOW, 25);
  bool startEdge = startBtn.edge(START_PIN, LOW, 25);
  slowSw.edge(SLOW_PIN, LOW, 35);
  fastSw.edge(FAST_PIN, LOW, 35);
  bool slow = slowSw.stable == LOW, fast = fastSw.stable == LOW;
  if (slow && fast) {
    if (switchValid && running) {
      fault("SPEED_SWITCH_INVALID");
    }
    switchValid = false;
  } else {
    uint8_t m = slow ? 0 : fast ? 2 : 1;
    bool changed = !switchValid || m != speedMode;
    switchValid = true;
    if (changed) {
      speedMode = m;
      stepHz = SPEED_HZ[m];
      if (running && !ledcWriteTone(STEP_PIN, stepHz)) {
        fault("PWM_FAILED");
      }
    }
  }
  // STOP level has priority, including simultaneous START or a held STOP.
  if (stopBtn.stable == LOW || digitalRead(STOP_PIN) == LOW) {
    if (running) {
      belt(false);
      reply("STATE:STOP");
    }
    if (stopBtn.stable == LOW && !stopPressHandled) {
      stopPressHandled = true;
      requestStopReset();
    }
    return;
  }
  stopPressHandled = false;
  if (startEdge) {
    startBelt();
  }
}

void readAs5600() {
  uint32_t now = millis();
  if (now - asLastSample < 20) {
    return;
  }
  asLastSample = now;
  Wire.beginTransmission(AS5600_ADDRESS);
  Wire.write((uint8_t)0x0B);
  bool ok = Wire.endTransmission(false) == 0;
  if (ok) {
    ok = Wire.requestFrom(AS5600_ADDRESS, (uint8_t)1) == 1;
  }
  if (ok) {
    ok = (Wire.read() & 0x38) == 0x20; // magnet present, neither weak nor strong
  }
  int raw = 0;
  if (ok) {
    Wire.beginTransmission(AS5600_ADDRESS);
    Wire.write((uint8_t)0x0C);
    ok = Wire.endTransmission(false) == 0;
  }
  if (ok) {
    ok = Wire.requestFrom(AS5600_ADDRESS, (uint8_t)2) == 2;
  }
  if (ok) {
    raw = ((Wire.read() & 0x0F) << 8) | Wire.read();
  }
  if (!ok) {
    asBaseline = asValid = false;
    rpm = 0;
    return;
  }
  asRaw = raw;
  if (!asBaseline || now - asPrevTime > 100) {
    asBaseline = true;
    asValid = false;
    asPrev = raw;
    asPrevTime = asWindowTime = now;
    asDelta = 0;
    return;
  }
  int delta = raw - asPrev;
  if (delta > 2048) {
    delta -= 4096;
  }
  if (delta < -2048) {
    delta += 4096;
  }
  asDelta += delta;
  asPrev = raw;
  asPrevTime = now;
  if (now - asWindowTime >= 200) {
    rpm = abs(asDelta) * 60000.0f / (4096.0f * (now - asWindowTime));
    asDelta = 0;
    asWindowTime = now;
    asValid = true;
  }
}

void sendTiming() {
  String line = "CFG:";
  for (int i = 0; i < 10; i++) {
    if (i) {
      line += ",";
    }
    line += timing.v[i];
  }
  reply(line);
}

bool parseTiming(const String& c, Timing& t) {
  unsigned int pos = 7;
  for (int i = 0; i < 10; i++) {
    uint32_t n = 0;
    unsigned int digits = 0;
    while (pos < c.length() && c[pos] >= '0' && c[pos] <= '9') {
      n = n * 10 + (c[pos++] - '0');
      if (++digits > 4) {
        return false;
      }
    }
    if (!digits) {
      return false;
    }
    t.v[i] = n;
    if (i < 9) {
      if (pos >= c.length() || c[pos++] != ',') {
        return false;
      }
    }
  }
  return pos == c.length() && timingValid(t);
}

void command(String c) {
  c.trim();
  c.toUpperCase();
  if (c == "GETCFG") {
    sendTiming();
    return;
  }
  if (c.startsWith("SETCFG:")) {
    if (running || a1.phase || a2.phase || stopResetPending) {
      reply("ERR:CFG_STOP_FIRST");
      return;
    }
    Timing t;
    if (!parseTiming(c, t)) {
      reply("ERR:CFG_INVALID");
      return;
    }
    if (!prefsReady || prefs.putBytes("v2", &t, sizeof(t)) != sizeof(t)) {
      reply("ERR:CFG_SAVE_FAILED");
      return;
    }
    timing = t;
    reply("ACK:CFG");
    sendTiming();
    return;
  }
  if (c == "START" || c == "STOP" || c == "ESTOP" || c == "E-STOP" || c == "RESET" || c == "CLEAR" || c == "TEST1" || c == "TEST2" || c.startsWith("SPEED:")) {
    reply("ERR:PHYSICAL_CONTROL_ONLY");
    return;
  }
  if (c == "Y" || c == "B" || c == "R") {
    if (!running || locked) {
      reply(String("REJECT:") + c + ":NOT_RUNNING");
      sendTelemetry();
      return;
    }
    if (!q0) {
      reply(String("REJECT:") + c + ":NO_ENTRY");
      sendTelemetry();
      return;
    }
    if (!q1.put(c[0])) {
      reply(String("REJECT:") + c + ":QUEUE_FULL");
      fault("QUEUE_FULL");
      sendTelemetry();
      return;
    }
    q0--;
    classified++;
    reply("ACK:" + c);
    sendTelemetry();
    return;
  }
  reply("ERR:UNKNOWN_COMMAND");
}

void setup() {
  Serial.begin(SERIAL_BAUD);
  loadTiming();
  pinMode(SENSOR1, INPUT);
  pinMode(SENSOR2, INPUT);
  pinMode(SENSOR3, INPUT);
  s1.begin(SENSOR1);
  s2.begin(SENSOR2);
  s3.begin(SENSOR3);
  pinMode(START_PIN, INPUT_PULLUP);
  pinMode(STOP_PIN, INPUT_PULLUP);
  pinMode(SLOW_PIN, INPUT_PULLUP);
  pinMode(FAST_PIN, INPUT_PULLUP);
  startBtn.begin(START_PIN);
  stopBtn.begin(STOP_PIN);
  slowSw.begin(SLOW_PIN);
  fastSw.begin(FAST_PIN);
  pinMode(DIR_PIN, OUTPUT);
  pinMode(EN_PIN, OUTPUT);
  pinMode(MS1, OUTPUT);
  pinMode(MS2, OUTPUT);
  digitalWrite(DIR_PIN, LOW);
  digitalWrite(EN_PIN, HIGH);
  digitalWrite(MS1, HIGH);
  digitalWrite(MS2, HIGH);
  servo1.setPeriodHertz(50);
  servo2.setPeriodHertz(50);
  servo1.attach(SERVO1, 500, 2500);
  servo2.attach(SERVO2, 500, 2500);
  servo1.write(HOME);
  servo2.write(HOME);
  pwmReady = ledcAttach(STEP_PIN, stepHz, 8);
  belt(false);
  readControls();
  Wire.begin(SDA_PIN, SCL_PIN, 100000);
  Wire.setTimeOut(5);
  WiFi.mode(WIFI_AP);
  IPAddress ip(192, 168, 4, 1), mask(255, 255, 255, 0);
  if (WiFi.softAPConfig(ip, ip, mask) && WiFi.softAP(SSID, PASSWORD)) {
    server.begin();
    wifiStarted = true;
    Serial.println("WiFi: ESP32_ColorSort");
    Serial.print("ESP32 IP: ");
    Serial.println(WiFi.softAPIP());
    Serial.println("TCP Port: 5000");
  } else {
    fault("AP_START_FAILED");
  }
  if (!pwmReady) {
    fault("PWM_ATTACH_FAILED");
  }
}

void loop() {
  readControls();
  if (wifiStarted) {
    if (!client || !client.connected()) {
      if (running) {
        reply("WARN:CLIENT_LOST");
        requestStopReset();
      }
      client.stop();
      rx = "";
      discardLine = false;
      client = server.available();
      if (client) {
        client.setNoDelay(true);
        reply("STATE:STOP");
        sendTelemetry();
        sendTiming();
      }
    }
  }
  updatePush(a1);
  updatePush(a2);
  finishStopReset();
  bool e1 = s1.edge(SENSOR1, ACTIVE), e2 = s2.edge(SENSOR2, ACTIVE), e3 = s3.edge(SENSOR3, ENTRY_ACTIVE);
  // Keep reading the sensors even while stopped, so the gates can re-arm.
  // Only a genuine new edge after re-arm can enter the sorting logic below.
  uint32_t gateNow = millis();
  bool rawE1 = e1, rawE2 = e2;
  e1 = gate1.accept(e1, s1, ACTIVE, gateNow);
  e2 = gate2.accept(e2, s2, ACTIVE, gateNow);
  if (running && rawE1 && !e1) {
    reply("WARN:IR1_IGNORED_GATE");
  }
  if (running && rawE2 && !e2) {
    reply("WARN:IR2_IGNORED_GATE");
  }
  // Process downstream first: simultaneous IR1/IR2 edges belong to separate
  // objects, so a newly transferred Q2 item must not be consumed by IR2.
  if (running && e2) {
    char c = q2.peek();
    if (c == 'B') {
      if (a2.phase) {
        fault("SERVO2_BUSY");
      } else {
        q2.pop();
        startPush(a2, 'B');
      }
    } else if (c == 'R') {
      q2.pop();
      reply("DONE:R");
    } else {
      reply("WARN:UNEXPECTED_SENSOR2");
    }
  }
  if (running && e1) {
    char c = q1.peek();
    if (c == 'Y') {
      if (a1.phase) {
        fault("SERVO1_BUSY");
      } else {
        q1.pop();
        startPush(a1, 'Y');
      }
    } else if (c == 'B' || c == 'R') {
      if (!q2.put(c)) {
        fault("QUEUE2_FULL");
      } else {
        q1.pop();
      }
    } else {
      reply("WARN:UNEXPECTED_SENSOR1");
    }
  }
  if (e3) {
    if (running) {
      if (q0 == 32) {
        fault("ENTRY_QUEUE_FULL");
      } else {
        q0++;
        entered++;
        reply(String("ENTRY:") + entered);
        sendTelemetry();
      }
    } else if (client && client.connected()) {
      reply("WARN:ENTRY_WHILE_STOPPED");
    }
  }
  // Poll entry before accepting color commands so an entry edge can authorize its color.
  for (int n = 0; client && client.connected() && client.available() && n < 128; n++) {
    char ch = client.read();
    if (ch == '\n') {
      if (!discardLine) {
        command(rx);
      }
      rx = "";
      discardLine = false;
    } else if (ch != '\r' && !discardLine) {
      if (rx.length() < 63) {
        rx += ch;
      } else {
        rx = "";
        discardLine = true;
        reply("WARN:LINE_TOO_LONG");
      }
    }
  }
  readAs5600();
  readIna219();
  if (client && client.connected() && millis() - telemLast >= TELEM_MS) {
    sendTelemetry();
  }
}