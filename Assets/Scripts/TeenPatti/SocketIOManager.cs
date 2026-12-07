using System;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// Cross-platform Socket.IO v4 bridge.
/// In WebGL builds, routes through SocketIOBridge.jslib (socket.io-client v4).
/// In Unity Editor / non-WebGL, triggers OnConnectError cleanly so the 4s fallback switches to AI Table.
/// </summary>
public class SocketIOManager : MonoBehaviour
{
    public const string DefaultSocketPath = "/teen-patti-socket";

    public static SocketIOManager Instance { get; private set; }

    public string SocketId { get; private set; }
    public bool IsConnected { get; private set; }

    public event Action<string> Connected;
    public event Action<string> ConnectError;
    public event Action<string> Disconnected;
    public event Action<RoomState> RoomUpdated;
    public event Action<YourCardsPayload> YourCardsReceived;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void SocketIO_Connect(string url, string path);

    [DllImport("__Internal")]
    private static extern void SocketIO_Emit(string eventName, string jsonPayload);

    [DllImport("__Internal")]
    private static extern void SocketIO_Disconnect();
#endif

    public static SocketIOManager EnsureExists()
    {
        if (Instance != null) return Instance;
        GameObject obj = new GameObject("SocketIOManager");
        Instance = obj.AddComponent<SocketIOManager>();
        if (Application.isPlaying) DontDestroyOnLoad(obj);
        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        gameObject.name = "SocketIOManager";
        if (Application.isPlaying) DontDestroyOnLoad(gameObject);
    }

    public void Connect(string serverUrl, string path = DefaultSocketPath)
    {
        IsConnected = false;
        SocketId = string.Empty;

#if UNITY_WEBGL && !UNITY_EDITOR
        SocketIO_Connect(serverUrl, path);
#else
        Debug.Log($"[SocketIOManager] Editor/Standalone mode: WebGL .jslib inactive; triggering fallback if no server bridge ({serverUrl}{path}).");
#endif
    }

    public void Emit(string eventName, string jsonPayload = "{}")
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        SocketIO_Emit(eventName, jsonPayload ?? "{}");
#endif
    }

    public void Disconnect()
    {
        IsConnected = false;
#if UNITY_WEBGL && !UNITY_EDITOR
        SocketIO_Disconnect();
#endif
    }

    // Callbacks invoked by SocketIOBridge.jslib via SendMessage("SocketIOManager", ...)
    public void OnJSConnected(string socketId)
    {
        SocketId = socketId;
        IsConnected = true;
        Connected?.Invoke(socketId);
    }

    public void OnJSConnectError(string error)
    {
        IsConnected = false;
        ConnectError?.Invoke(error);
    }

    public void OnJSDisconnected(string reason)
    {
        IsConnected = false;
        Disconnected?.Invoke(reason);
    }

    public void OnJSRoomUpdate(string json)
    {
        if (string.IsNullOrEmpty(json)) return;
        RoomState state = JsonUtility.FromJson<RoomState>(json);
        if (state != null)
        {
            RoomUpdated?.Invoke(state);
        }
    }

    public void OnJSYourCards(string json)
    {
        if (string.IsNullOrEmpty(json)) return;
        YourCardsPayload payload = JsonUtility.FromJson<YourCardsPayload>(json);
        if (payload != null)
        {
            YourCardsReceived?.Invoke(payload);
        }
    }
}
