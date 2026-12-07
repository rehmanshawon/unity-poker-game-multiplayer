mergeInto(LibraryManager.library, {
  SocketIO_Connect: function(urlPtr, pathPtr) {
    var url = UTF8ToString(urlPtr);
    var path = UTF8ToString(pathPtr);

    function startSocket() {
      try {
        if (window._tpSocket) {
          window._tpSocket.disconnect();
          window._tpSocket = null;
        }
        var socket = window.io(url, {
          path: path,
          transports: ["websocket", "polling"],
          reconnectionAttempts: 2,
          timeout: 4000
        });
        window._tpSocket = socket;

        socket.on("connect", function() {
          SendMessage("SocketIOManager", "OnJSConnected", socket.id || "");
        });
        socket.on("connect_error", function(err) {
          SendMessage("SocketIOManager", "OnJSConnectError", err ? String(err.message || err) : "connect_error");
        });
        socket.on("disconnect", function(reason) {
          SendMessage("SocketIOManager", "OnJSDisconnected", String(reason || "disconnect"));
        });
        socket.on("room_update", function(data) {
          SendMessage("SocketIOManager", "OnJSRoomUpdate", JSON.stringify(data || {}));
        });
        socket.on("your_cards", function(data) {
          SendMessage("SocketIOManager", "OnJSYourCards", JSON.stringify(data || {}));
        });
      } catch (e) {
        SendMessage("SocketIOManager", "OnJSConnectError", String(e));
      }
    }

    if (typeof window.io === "function") {
      startSocket();
    } else {
      var script = document.createElement("script");
      script.src = "https://cdn.socket.io/4.8.1/socket.io.min.js";
      script.onload = startSocket;
      script.onerror = function() {
        SendMessage("SocketIOManager", "OnJSConnectError", "Failed to load socket.io client");
      };
      document.head.appendChild(script);
    }
  },

  SocketIO_Emit: function(eventPtr, jsonPtr) {
    var eventName = UTF8ToString(eventPtr);
    var jsonStr = UTF8ToString(jsonPtr);
    if (!window._tpSocket) return;
    try {
      var payload = jsonStr ? JSON.parse(jsonStr) : {};
      window._tpSocket.emit(eventName, payload);
    } catch (e) {
      window._tpSocket.emit(eventName);
    }
  },

  SocketIO_Disconnect: function() {
    if (window._tpSocket) {
      window._tpSocket.disconnect();
      window._tpSocket = null;
    }
  }
});
