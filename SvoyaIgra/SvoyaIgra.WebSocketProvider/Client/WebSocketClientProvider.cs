using log4net;
using System;
using WebSocketSharp;

namespace SvoyaIgra.WebSocketProvider.Client
{
    public delegate void ClosedEventHandler();
    public delegate void OpenedEventHandler();
    public delegate void ErrorEventHandler(string message);
    public delegate void MessageReceivedEventHandler(string message);

    /// <summary>One connection to a button server; its events come on a thread of its own.</summary>
    public interface IWebSocketClient : IDisposable
    {
        event ClosedEventHandler? Closed;
        event OpenedEventHandler? Opened;
        event ErrorEventHandler? Error;
        event MessageReceivedEventHandler? Received;

        /// <summary>False when the server is not there.</summary>
        bool Connect();
        bool Send(string message);
    }

    public class WebSocketClientProvider : IWebSocketClient
    {
        private static readonly ILog _log = LogManager.GetLogger(typeof(WebSocketClientProvider));

        public event ClosedEventHandler? Closed;
        public event OpenedEventHandler? Opened;
        public event ErrorEventHandler? Error;
        public event MessageReceivedEventHandler? Received;

        private readonly WebSocket _ws;
        private readonly string _wsUri;

        public WebSocketClientProvider(string uri)
        {
            _wsUri = uri;
            _ws = new WebSocket(uri);

            _ws.OnOpen += OnWebsocketOpen;
            _ws.OnClose += OnWebsocketClose;
            _ws.OnError += OnWebsocketError;
            _ws.OnMessage += OnWebsocketReceived;
        }

        public WebSocketClientProvider() : this("ws://localhost:81")
        {
            
        }
        
        public bool Connect()
        {
            try
            {
                _log.Debug($"Try to connect to the server {_wsUri}");
                _ws.Connect();
                // WebSocketSharp does not throw when the server is not there: it only raises Closed.
                if (_ws.ReadyState != WebSocketState.Open)
                {
                    _log.Error($"No connection to the server {_wsUri}");
                    return false;
                }
                _log.Debug($"Connected to the server {_wsUri}");
                return true;
            }
            catch (Exception e)
            {
                _log.Error($"Error during connect to the server", e);
                return false;
            }
        }

        public bool Send(string message)
        {
            try
            {
                _log.Debug($"Try to send message: {message}");
                _ws.Send(message);
                return true;
            }
            catch (Exception e)
            {
                _log.Error($"Error during send to the server", e);
                Error?.Invoke(e.Message);
                return false;
            }

        }

        private void OnWebsocketOpen(object sender, EventArgs e)
        {
            _log.Info($"Websocket opened");
            Opened?.Invoke();
        }

        private void OnWebsocketClose(object sender, CloseEventArgs e)
        {
            _log.Info($"Websocket closed. Code: {e.Code}, Reason: {e.Reason}");
            Closed?.Invoke();
        }

        private void OnWebsocketError(object sender, WebSocketSharp.ErrorEventArgs e)
        {
            _log.Error($"Websocket error", e.Exception);
            Error?.Invoke(e.Message);
        }

        private void OnWebsocketReceived(object sender, MessageEventArgs e)
        {
            _log.Debug($"Websocket received: {e.Data}");
            Received?.Invoke(e.Data);
        }

        public void Dispose()
        {
            _log.Debug("Closing WS connection...");
            _ws.Close();
            _log.Debug("Closed WS connection.");
        }
    }
}
