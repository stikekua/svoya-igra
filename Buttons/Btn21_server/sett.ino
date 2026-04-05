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
  db.init(kk::btnClients, clients);

  // settings
  sett.begin(true, PROJECT_NAME); //enable captive, mdns <PROJECT_NAME>.local
  sett.onBuild(build);
  sett.onUpdate(update);

  //read structs
  db["btnClients"].writeTo(clients);
}

enum Tabs : uint8_t {
  Game,
  Settings,
  Config,
  Debug,
} static tab;

// ========== build ==========
void build(sets::Builder &b)
{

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
        if (b.Button("Start", sets::Colors::Green)) {
          EVH_start();
        }
        if (b.Button("Next", sets::Colors::Blue)) {
          EVH_next();
        }
        if (b.Button("Reset", sets::Colors::Red)) {
          EVH_reset();
        }
      }
      {
        sets::Group g(b, "");
        b.LED("led_started"_h, "Started", started);
        b.LabelNum("lbl_duration"_h, "Round duratuon", duration);
      }
      {
        sets::Group g(b, "Buttons");
        {
          sets::Row g(b);          
          b.LED("led_r_s"_h, "R", (millis() - clientsStatus[0].timestamp) < 6000);
          b.LabelNum("lbl_r_b"_h, "", clientsStatus[0].battery);
        }
        {
          sets::Row g(b);
          b.LED("led_g_s"_h, "G", (millis() - clientsStatus[1].timestamp) < 6000);
          b.LabelNum("lbl_g_b"_h, "", clientsStatus[1].battery);
        }
        {
          sets::Row g(b);
          b.LED("led_b_s"_h, "B", (millis() - clientsStatus[2].timestamp) < 6000);
          b.LabelNum("lbl_b_b"_h, "", clientsStatus[2].battery);
        }
        {
          sets::Row g(b);
          b.LED("led_y_s"_h, "Y", (millis() - clientsStatus[3].timestamp) < 6000);
          b.LabelNum("lbl_y_b"_h, "", clientsStatus[3].battery);
        }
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
        b.Switch("Permit pairing", &permitPairing);
        b.LabelNum("lbl_battery"_h, "Battery", batteryValue);
      }
      {
        sets::Group g(b, "Buttons");
        {
          sets::Row g(b);
          b.LabelNum("", clients[0].id);
          stringifyMAC(clients[0].mac, macStr, sizeof(macStr));
          b.Label("R", macStr);
          b.LabelNum("lbl_r_b"_h, "", clientsStatus[0].battery);
          b.LabelNum("lbl_r_t"_h, "", clientsStatus[0].timestamp);
        }
        {
          sets::Row g(b);
          b.LabelNum("", clients[1].id);
          stringifyMAC(clients[1].mac, macStr, sizeof(macStr));
          b.Label("G", macStr);
          b.LabelNum("lbl_g_b"_h, "", clientsStatus[1].battery);
          b.LabelNum("lbl_g_t"_h, "", clientsStatus[1].timestamp);
        }
        {
          sets::Row g(b);
          b.LabelNum("", clients[2].id);
          stringifyMAC(clients[2].mac, macStr, sizeof(macStr));
          b.Label("B", macStr);
          b.LabelNum("lbl_b_b"_h, "", clientsStatus[2].battery);
          b.LabelNum("lbl_b_t"_h, "", clientsStatus[2].timestamp);
        }
        {
          sets::Row g(b);
          b.LabelNum("", clients[3].id);
          stringifyMAC(clients[3].mac, macStr, sizeof(macStr));
          b.Label("Y", macStr);
          b.LabelNum("lbl_y_b"_h, "", clientsStatus[3].battery);
          b.LabelNum("lbl_y_t"_h, "", clientsStatus[3].timestamp);
        }
      }
      break;

    case Tabs::Debug:
      {
        sets::Buttons btns(b);
        if (b.Button("Red", sets::Colors::Red)) {
          EVH_buttonPressed(cButton::RED);
        }
        if (b.Button("Green", sets::Colors::Green)) {
          EVH_buttonPressed(cButton::GREEN);
        }
        if (b.Button("Blue", sets::Colors::Blue)) {
          EVH_buttonPressed(cButton::BLUE);
        }
        if (b.Button("Yellow", sets::Colors::Yellow)) {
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
    // Tabs::Game:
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

//    case Tabs::Settings:
//      ;
//      break;
    // Tabs::Config:
      u.update("lbl_battery"_h, batteryValue);

      u.update("lbl_r_b"_h, clientsStatus[0].battery);
      u.update("lbl_r_t"_h, clientsStatus[0].timestamp);
      if(clientsStatus[0].timestamp > 0)
        u.update("led_r_s"_h, (millis() - clientsStatus[0].timestamp) < 10000);
      else      
        u.updateColor("led_r_s"_h, sets::Colors::Gray);
      
      u.update("lbl_g_b"_h, clientsStatus[1].battery);
      u.update("lbl_g_t"_h, clientsStatus[1].timestamp);
      if(clientsStatus[1].timestamp > 0)
        u.update("led_g_s"_h, (millis() - clientsStatus[1].timestamp) < 10000);
      else      
        u.updateColor("led_g_s"_h, sets::Colors::Gray);
        
      u.update("lbl_b_b"_h, clientsStatus[2].battery);
      u.update("lbl_b_t"_h, clientsStatus[2].timestamp);
      if(clientsStatus[2].timestamp > 0)
        u.update("led_b_s"_h, (millis() - clientsStatus[2].timestamp) < 10000);
      else      
        u.updateColor("led_b_s"_h, sets::Colors::Gray);

      
      u.update("lbl_y_b"_h, clientsStatus[3].battery);
      u.update("lbl_y_t"_h, clientsStatus[3].timestamp);
      if(clientsStatus[3].timestamp > 0)
        u.update("led_y_s"_h, (millis() - clientsStatus[3].timestamp) < 10000);
      else      
        u.updateColor("led_y_s"_h, sets::Colors::Gray);

    // Tabs::Debug:
      u.update(H(log), logger); // отправить лог

}

sets::Colors findSettColor(cButton btn) {
  uint32_t idx = buttonId2Index(btn);
  return buttonSettColors[idx];
}
