#define PROJECT_NAME "SGButtons"

#define AP_SSID "SGButtonsAP"
#define AP_PASS "12345678"

#include <GyverDBFile.h>
#include <LittleFS.h>
GyverDBFile db(&LittleFS, "/data.db");

DB_KEYS(kk,
  btnsBlockTime,
  roundDuration,
  btnClients  
);

#include <SettingsESP.h>
SettingsESP sett(PROJECT_NAME, &db);

IPAddress _apIP(192, 168, 5, 1); // or use <PROJECT_NAME>.local

#define BUTTON_CLIENT_COUNT 4

#include <espnow.h>
#define CHANNEL 1
uint8_t myMac[6];
bool permitPairing = false;

struct ButtonClient {
    uint8_t id;
    uint8_t mac[6];
};
ButtonClient clients[] = {{0, {0,0,0,0,0,0}}, {0, {0,0,0,0,0,0}}, {0, {0,0,0,0,0,0}}, {0, {0,0,0,0,0,0}}};

struct ButtonClientStatus {
    uint8_t id;
    int battery;
    unsigned long timestamp;
};
ButtonClientStatus clientsStatus[] = {{0, 0, 0}, {0, 0, 0}, {0, 0, 0}, {0, 0, 0}};

#include <WebSocketsServer.h>
WebSocketsServer webSocket = WebSocketsServer(81);

#include <timer.h>
Timer printTimer(1000);
Timer gameTimer(500);
#define ROUND_TIME 32

#include <Adafruit_NeoPixel.h>
#define LED_PIN    4
#define LED_COUNT 32
#define LED2_PIN   5
#define LED2_COUNT 4

Adafruit_NeoPixel mainStrip(LED_COUNT, LED_PIN, NEO_GRB + NEO_KHZ800);
Adafruit_NeoPixel stateStrip(LED2_COUNT, LED2_PIN, NEO_GRB + NEO_KHZ800);

#include "GyverButton.h"
#define BTN_PIN 12
GButton btn(BTN_PIN, LOW_PULL, NORM_OPEN);

int batteryValue;

// Web2Server
const char SG_NEXT[] = "SGNext";
const char SG_RESET[] = "SGReset";
const char SG_START[] = "SGStart";
char ButtonStateMsg[20];

enum cButton { RED = 1, GREEN = 2, BLUE = 4, YELLOW = 8 };
enum cCommand { CMD_NULL, CMD_SELECT, CMD_DESELECT, CMD_RELEASE, CMD_ENABLE };
uint32_t buttonColors[] = {
  mainStrip.Color(125, 0, 0), // red
  mainStrip.Color(0,  125, 0), // green
  mainStrip.Color(0,  0, 125), // blue
  mainStrip.Color(150, 125, 0)  // yellow
};
sets::Colors buttonSettColors[] = {
  sets::Colors::Red,
  sets::Colors::Green,
  sets::Colors::Blue,
  sets::Colors::Yellow
};


//game status
bool started = false;
uint8_t duration = 0;
//memory queue
int queue[4] = {0, 0, 0, 0};
//queue selector
int queueSelector = 0;

enum MessageType { PAIRING = 17,
                   DATA = 1,
                   STATE = 2};
MessageType messageType;

//Structures to send data
typedef struct struct_message_in {
  uint8_t msgType;
  uint8_t id;
  bool pressed;
  bool falsestart;
  bool selected;
  bool deselected;
} struct_message_in;
typedef struct struct_message_out {
  uint8_t msgType;
  uint8_t id;
  bool enable;
  bool select;
  bool deselect;
  bool release;
} struct_message_out;
typedef struct struct_pairing {
  uint8_t msgType;
  uint8_t id;
  uint8_t macAddr[6];
  uint8_t channel;
} struct_pairing;
typedef struct struct_status {
  uint8_t msgType;
  uint8_t id;
  uint16_t battery;
} struct_status;

// Create a structure objects
struct_message_in msgIn;
struct_message_out msgOut;
struct_pairing pairing;
struct_status msgStatus;

void setup() {
  Serial.begin(115200);
  delay(10);

  //LED
  ledInit();
  
  WiFi.persistent(false);
  WiFi.mode(WIFI_AP_STA);
  Serial.println();
  Serial.print("My MAC Address:  ");
  Serial.println(WiFi.macAddress());
  WiFi.macAddress(myMac);
  WiFi.disconnect();
  delay(1000);

  WiFi.softAPConfig(_apIP, _apIP, IPAddress(255, 255, 255, 0));
  WiFi.softAP(AP_SSID, AP_PASS, 1);

  WiFi.printDiag(Serial);

  for (uint8_t t = 4; t > 0; t--) {
    LED_stateLed(map(t,4,1,0,3));
    Serial.printf("[SETUP] BOOT WAIT %d...\r\n", t);
    Serial.flush();
    delay(1000);
  }

  // Settings
  sett_begin();

  // Init webSocket server
  webSocketInit();
  
  // Init ESP-NOW
  if (!espnow_init()) {
    Serial.println("Error initializing ESP-NOW");
  }

  // Read Button clients mac and add it  
  tryRegisterButton(cButton::RED);
  tryRegisterButton(cButton::GREEN);
  tryRegisterButton(cButton::BLUE);
  tryRegisterButton(cButton::YELLOW);
  
  LED_stateOff();

  //reset
  EVH_reset();
}

void loop() {
  sett.tick();
  
  webSocket.loop();

  if (gameTimer.ready()) {
    if(!started){
      LED_stateWaiting(0);
    }
    if (started && (duration < ROUND_TIME * 2)) {
      duration++;
      LED_showTimer();
    }
  }

  if (printTimer.ready()) {
    //ADC
    batteryValue = analogRead(A0); // 0..1023
    //Serial.print("batteryValue = ");
    //Serial.println(batteryValue);
  }

  btn.tick();
  if (btn.isClick()) {
    Serial.println("Click");
    if(!started){
      EVH_start();
    } else {
      EVH_next();
    }
  }
  if (btn.isHolded()) {
    Serial.println("Holded");
    EVH_reset();
  }

}

void tryRegisterButton(cButton button) {
  Serial.print("tryRegisterButton: "); Serial.println(button);
  uint8_t i = buttonId2Index(button);

  if(clients[i].id == 0){
    Serial.println("Empty client cfg");
    return;
  }
  Serial.print("MAC from DB ");
  printMAC(clients[i].mac);
  Serial.println();
  
  if(!isMACEmpty(clients[i].mac)){
    espnow_register(clients[i].mac);
  }
}
