// Reverse Vending Machine - Arduino Uno
// Windows commands: START / STOP / STATUS / RESET / CALIBRATE

const byte irSensorPin = 2;
const byte trigPin = 3;
const byte echoPin = 4;
const byte metalSensorPin = 5;

const bool irActiveLow = true;

const unsigned long echoTimeoutUs = 8000;
const unsigned long scanTimeoutMs = 8000;
const unsigned long approachTimeoutMs = 2500;
const unsigned long clearConfirmMs = 120;
const unsigned long resultCooldownMs = 300;

const byte calibrationReadings = 12;
const int maxSensorDistanceCM = 80;
const byte bottleDetectChangeCM = 2;

// Tune these according to bottle speed through the pipe.
const unsigned long smallMaxDurationMs = 450;
const unsigned long mediumMaxDurationMs = 1200;

bool machineStarted = false;
bool scanning = false;
bool bottleAtUltrasonic = false;
bool waitingForIrClear = false;
bool calibrated = false;

int emptyPipeDistanceCM = -1;
int closestBottleDistanceCM = -1;
int maxDistanceChangeCM = 0;

unsigned long scanStartedAt = 0;
unsigned long clearStartedAt = 0;
unsigned long lastResultAt = 0;

void setup()
{
  Serial.begin(9600);

  pinMode(irSensorPin, INPUT_PULLUP);
  pinMode(trigPin, OUTPUT);
  pinMode(echoPin, INPUT);
  pinMode(metalSensorPin, INPUT); // Make sure external resistor is used if needed

  digitalWrite(trigPin, LOW);

  Serial.println("READY");
  calibrateEmptyPipe();
}

void loop()
{
  handleSerialCommand();

  if (!machineStarted)
  {
    delay(10);
    return;
  }

  if (!calibrated)
  {
    Serial.println("ERROR:NOT_CALIBRATED");
    machineStarted = false;
    delay(250);
    return;
  }

  bool irDetected = isIrDetected();

  if (waitingForIrClear)
  {
    if (!irDetected)
    {
      waitingForIrClear = false;
      clearStartedAt = 0;
    }
    delay(10);
    return;
  }

  if (!scanning && irDetected && (millis() - lastResultAt > resultCooldownMs))
  {
    startBottleScan();
  }

  if (scanning)
  {
    updateBottleScan(irDetected);
  }

  delay(10);
}

void handleSerialCommand()
{
  if (Serial.available() == 0) return;

  String command = Serial.readStringUntil('\n');
  command.trim();
  command.toUpperCase();

  if (command == "START")
  {
    if (!calibrated) calibrateEmptyPipe();
    machineStarted = calibrated;
    scanning = false;
    bottleAtUltrasonic = false;
    waitingForIrClear = isIrDetected();
    Serial.println(calibrated ? "MACHINE:STARTED" : "ERROR:NOT_CALIBRATED");
  }
  else if (command == "STOP")
  {
    machineStarted = false;
    scanning = false;
    bottleAtUltrasonic = false;
    waitingForIrClear = false;
    Serial.println("MACHINE:STOPPED");
  }
  else if (command == "RESET")
  {
    scanning = false;
    bottleAtUltrasonic = false;
    waitingForIrClear = isIrDetected();
    Serial.println("RESET:OK");
  }
  else if (command == "CALIBRATE")
  {
    machineStarted = false;
    scanning = false;
    bottleAtUltrasonic = false;
    waitingForIrClear = false;
    calibrateEmptyPipe();
  }
  else if (command == "STATUS")
  {
    Serial.println(calibrated ? "STATUS:ONLINE" : "STATUS:NOT_CALIBRATED");
  }
}

void calibrateEmptyPipe()
{
  Serial.println("CALIBRATION:START");

  int readings[calibrationReadings];
  int validReadings = 0;

  for (int i = 0; i < calibrationReadings; i++)
  {
    int distance = readDistanceCM();

    Serial.print("CALIBRATION_RAW_CM:");
    Serial.println(distance);

    if (distance > 0 && distance <= maxSensorDistanceCM)
    {
      readings[validReadings] = distance;
      validReadings++;
    }
    delay(35);
  }

  if (validReadings < 6)
  {
    calibrated = false;
    emptyPipeDistanceCM = -1;
    Serial.println("ERROR:CALIBRATION_FAILED");
    return;
  }

  sortReadings(readings, validReadings);
  emptyPipeDistanceCM = readings[validReadings / 2]; // Median value selection
  calibrated = true;

  Serial.print("CALIBRATED:EMPTY_DISTANCE_CM:");
  Serial.println(emptyPipeDistanceCM);
}

void startBottleScan()
{
  scanning = true;
  bottleAtUltrasonic = false;
  scanStartedAt = millis();
  clearStartedAt = 0;
  closestBottleDistanceCM = -1;
  maxDistanceChangeCM = 0;

  Serial.println("IR:DETECTED");
}

void updateBottleScan(bool irDetected)
{
  unsigned long now = millis();
  unsigned long elapsedSinceIrMs = now - scanStartedAt;

  int currentDistanceCM = readDistanceCM();
  bool bottleSeenByUltrasonic = false;

  if (currentDistanceCM > 0 && currentDistanceCM <= maxSensorDistanceCM)
  {
    int changeCM = abs(emptyPipeDistanceCM - currentDistanceCM);
    bottleSeenByUltrasonic = changeCM >= bottleDetectChangeCM;

    if (bottleSeenByUltrasonic && !bottleAtUltrasonic)
    {
      bottleAtUltrasonic = true;
      scanStartedAt = now; // Restarts timer to measure bottle length via HC sensor
      elapsedSinceIrMs = 0;
      clearStartedAt = 0;
      Serial.println("HC:DETECTED");
    }

    if (bottleSeenByUltrasonic && changeCM > maxDistanceChangeCM)
    {
      maxDistanceChangeCM = changeCM;
      closestBottleDistanceCM = currentDistanceCM;

      Serial.print("BOTTLE_DISTANCE_CM:");
      Serial.println(closestBottleDistanceCM);
    }
  }

  if (!bottleAtUltrasonic)
  {
    if (elapsedSinceIrMs >= approachTimeoutMs || !irDetected)
    {
      finishScanWithError("ERROR:NO_BOTTLE_CHANGE");
    }
    return;
  }

  unsigned long durationMs = now - scanStartedAt;

  if (bottleSeenByUltrasonic && durationMs < scanTimeoutMs)
  {
    clearStartedAt = 0;
    return;
  }

  if (clearStartedAt == 0)
  {
    clearStartedAt = now;
    return;
  }

  if ((now - clearStartedAt >= clearConfirmMs) || (durationMs >= scanTimeoutMs))
  {
    finishBottleScan(durationMs);
  }
}

void finishBottleScan(unsigned long durationMs)
{
  // If bottle passed too fast, ensure it's not a glitch
  if (durationMs < 80 || maxDistanceChangeCM < bottleDetectChangeCM)
  {
    finishScanWithError("ERROR:NO_BOTTLE_CHANGE");
    return;
  }

  String bottleSize = getBottleSizeByDuration(durationMs);
  bool metalDetected = (digitalRead(metalSensorPin) == HIGH);

  Serial.print("BOTTLE_LENGTH_MS:");
  Serial.println(durationMs);

  Serial.print("SIZE:"); Serial.print(bottleSize);
  Serial.print(";METAL:"); Serial.print(metalDetected ? "1" : "0");
  Serial.print(";DURATION:"); Serial.print(durationMs);
  Serial.print(";DISTANCE:"); Serial.print(closestBottleDistanceCM);
  Serial.print(";CHANGE:"); Serial.print(maxDistanceChangeCM);
  Serial.print(";EMPTY:"); Serial.println(emptyPipeDistanceCM);

  finishScan();
}

String getBottleSizeByDuration(unsigned long durationMs)
{
  if (durationMs <= smallMaxDurationMs)  return "SMALL";
  if (durationMs <= mediumMaxDurationMs) return "MEDIUM";
  return "LARGE";
}

bool isIrDetected()
{
  int value = digitalRead(irSensorPin);
  return irActiveLow ? (value == LOW) : (value == HIGH);
}

int readDistanceCM()
{
  digitalWrite(trigPin, LOW);
  delayMicroseconds(2);
  digitalWrite(trigPin, HIGH);
  delayMicroseconds(10);
  digitalWrite(trigPin, LOW);

  unsigned long duration = pulseIn(echoPin, HIGH, echoTimeoutUs);
  if (duration == 0) return -1;

  return duration / 58;
}

void sortReadings(int readings[], int count)
{
  for (int i = 0; i < count - 1; i++)
  {
    for (int j = i + 1; j < count; j++)
    {
      if (readings[j] < readings[i])
      {
        int temp = readings[i];
        readings[i] = readings[j];
        readings[j] = temp;
      }
    }
  }
}

void finishScanWithError(const char *errorMessage)
{
  Serial.println(errorMessage);
  finishScan();
}

void finishScan()
{
  scanning = false;
  bottleAtUltrasonic = false;
  waitingForIrClear = isIrDetected();
  lastResultAt = millis();
  digitalWrite(trigPin, LOW);
}