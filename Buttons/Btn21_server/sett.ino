char macStr[18];
sets::Logger logger(150);   // размер буфера

// ========== begin ==========
void sett_begin()
{

  // fs
#ifdef ESP32
  LittleFS.begin(true);
#else
  LittleFS.begin();
#endif

  // database
  db.begin();
  db.init(kk::btnsBlockTime, 500);
  db.init(kk::roundDuration, 30);

  // settings
  sett.begin(true, PROJECT_NAME); //enable captive, mdns <PROJECT_NAME>.local
  sett.onBuild(build);
  sett.onUpdate(update);
}

// ========== build ==========
void build(sets::Builder &b)
{
  enum Tabs : uint8_t {
    Game,
    Settings,
    Config,
    Debug,
  } static tab;

  if (b.Tabs("Game;Settings;Config;Debug", (uint8_t*)&tab)) {
    // при нажатии перезагружаемся и выходим
    b.reload();
    return;
  }

  switch (tab) {
    case Tabs::Game:
      {
        sets::Row g(b, "Queue");
        b.LED("led1"_h, "", false, sets::Colors::Gray, sets::Colors::Pink);
        b.LED("led2"_h, "", false, sets::Colors::Gray, sets::Colors::Pink);
        b.LED("led3"_h, "", false, sets::Colors::Gray, sets::Colors::Pink);
        b.LED("led4"_h, "", false, sets::Colors::Gray, sets::Colors::Pink);
      }
      {
        sets::Group g(b, "");
        b.LED("led"_h, "Current", false, sets::Colors::Gray, sets::Colors::Pink);
      }
      {
        sets::Buttons btns(b);
        if(b.Button("Start", sets::Colors::Green)){
          EVH_start();
        }
        if(b.Button("Next", sets::Colors::Blue)){
          EVH_next();
        }
        if(b.Button("Reset", sets::Colors::Red)){
          EVH_reset();
        }
      }
      {
        sets::Group g(b, "");
        b.LED("led_started"_h, "Started", started);
        b.LabelNum("lbl_duration"_h, "Round duratuon", duration);
      }
      break;

    case Tabs::Settings:
      {
        sets::Group g(b, "Game Settings");
        b.Number(kk::btnsBlockTime, "Block Time (ms)");
        b.Number(kk::roundDuration, "Round duration (s)");
      }
      break;

    case Tabs::Config:
      {
        sets::Group g(b, "ServerInfo");
        stringifyMAC(myMac, macStr, sizeof(macStr));
        b.Label("MAC", macStr);
      }
      {
        sets::Group g(b, "Buttons");
        stringifyMAC(clientAddress[0], macStr, sizeof(macStr));
        b.Label("R", macStr);
        stringifyMAC(clientAddress[1], macStr, sizeof(macStr));
        b.Label("G", macStr);
        stringifyMAC(clientAddress[2], macStr, sizeof(macStr));
        b.Label("B", macStr);
        stringifyMAC(clientAddress[3], macStr, sizeof(macStr));
        b.Label("Y", macStr);
      }
      break;

    case Tabs::Debug:
      {
        sets::Buttons btns(b);
        if(b.Button("Red", sets::Colors::Red)){
          EVH_buttonPressed(cButton::RED);
        }
        if(b.Button("Green", sets::Colors::Green)){
          EVH_buttonPressed(cButton::GREEN);
        }
        if(b.Button("Blue", sets::Colors::Blue)){
          EVH_buttonPressed(cButton::BLUE);
        }
        if(b.Button("Yellow", sets::Colors::Yellow)){
          EVH_buttonPressed(cButton::YELLOW);
        }
      }
      {
        b.Log(H(log), logger);

        if (b.Button("Test")) {
            // печатать как в Serial в любом месте в программе
            logger.println(millis());
        }
      }
      break;
  }
}

// ========== update ==========
static void update(sets::Updater &u)
{
  // отправить лог
  u.update(H(log), logger);

  u.update("led_started"_h, started);
  u.update("lbl_duration"_h, duration);

//current
  sets::Colors color = (queue[queueSelector] > 0 ) ? findSettColor(static_cast<cButton>( queue[queueSelector] )) : sets::Colors::Gray;
  u.updateColor("led"_h, color);
//queue
  color = (queue[0] != 0) ? findSettColor(static_cast<cButton>( queue[0] )) : sets::Colors::Gray;
  u.updateColor("led1"_h, color);
  color = (queue[1] != 0) ? findSettColor(static_cast<cButton>( queue[1] )) : sets::Colors::Gray;
  u.updateColor("led2"_h, color);
  color = (queue[2] != 0) ? findSettColor(static_cast<cButton>( queue[2] )) : sets::Colors::Gray;
  u.updateColor("led3"_h, color);
  color = (queue[3] != 0) ? findSettColor(static_cast<cButton>( queue[3] )) : sets::Colors::Gray;
  u.updateColor("led4"_h, color);

}

sets::Colors findSettColor(cButton btn) {
  uint32_t idx = buttonId2Index(btn);
  return buttonSettColors[idx];
}
