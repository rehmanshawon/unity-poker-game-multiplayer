using System.Collections;
using UnityEngine;

/// <summary>
/// Socket.IO-driven Teen Patti controller ("Multiplayer (Real Players + AI)" mode).
/// Includes a 4-second connection timeout that gracefully falls back to Local AI Table.
/// </summary>
public class MultiplayerTeenPattiController : MonoBehaviour, ITeenPattiGameController
{
    private TeenPattiUIManager ui;
    private SocketIOManager socket;
    private string playerName;
    private int localSeatIndex = 0;
    private int[] revealedCards;
    private string revealedRank = "";
    private bool hasReceivedRoomUpdate;
    private Coroutine timeoutCoroutine;

    public bool IsMultiplayer => true;
    public int LocalSeatIndex => localSeatIndex;

    public void Initialize(TeenPattiUIManager uiManager, string serverUrl, string name)
    {
        ui = uiManager;
        playerName = name;

        socket = SocketIOManager.EnsureExists();
        socket.Connected += HandleConnected;
        socket.ConnectError += HandleConnectError;
        socket.RoomUpdated += HandleRoomUpdate;
        socket.YourCardsReceived += HandleYourCards;

        ui.ShowLobbyStatus("Connecting to Teen Patti server...");
        socket.Connect(serverUrl, SocketIOManager.DefaultSocketPath);

        timeoutCoroutine = StartCoroutine(ConnectionTimeoutRoutine());
    }

    void OnDestroy()
    {
        if (socket != null)
        {
            socket.Connected -= HandleConnected;
            socket.ConnectError -= HandleConnectError;
            socket.RoomUpdated -= HandleRoomUpdate;
            socket.YourCardsReceived -= HandleYourCards;
        }
    }

    private IEnumerator ConnectionTimeoutRoutine()
    {
        yield return new WaitForSecondsRealtime(4.0f);
        if (!hasReceivedRoomUpdate)
        {
            FallbackToLocalAI("Server offline — switching to AI Table");
        }
    }

    private void HandleConnected(string socketId)
    {
        string safeName = playerName.Replace("\"", "");
        socket.Emit("join_multiplayer", $"{{\"playerName\":\"{safeName}\"}}");
    }

    private void HandleConnectError(string err)
    {
        if (!hasReceivedRoomUpdate)
        {
            FallbackToLocalAI("Server offline — switching to AI Table");
        }
    }

    private void FallbackToLocalAI(string toastMessage)
    {
        if (timeoutCoroutine != null) StopCoroutine(timeoutCoroutine);
        socket?.Disconnect();
        ui.SwitchToLocalFallback(toastMessage);
        Destroy(this);
    }

    private void HandleRoomUpdate(RoomState state)
    {
        hasReceivedRoomUpdate = true;
        if (timeoutCoroutine != null)
        {
            StopCoroutine(timeoutCoroutine);
            timeoutCoroutine = null;
        }

        if (state.seats != null && !string.IsNullOrEmpty(socket.SocketId))
        {
            foreach (SeatState s in state.seats)
            {
                if (s != null && s.id == socket.SocketId)
                {
                    localSeatIndex = s.seatIndex;
                    break;
                }
            }
        }

        if (state.phase == "playing" && state.seats != null && localSeatIndex < state.seats.Length &&
            state.seats[localSeatIndex].isBlind)
        {
            revealedCards = null;
            revealedRank = "";
        }

        ui.RenderRoom(state, state.phase == "showdown", revealedCards, revealedRank);
    }

    private void HandleYourCards(YourCardsPayload payload)
    {
        revealedCards = payload.cards;
        revealedRank = payload.rankName;
    }

    public void StartNow() => socket?.Emit("start_now");
    public void SeeCards() => socket?.Emit("see_cards");
    public void PlaceBet(bool isRaise) => socket?.Emit("place_bet", $"{{\"action\":\"{(isRaise ? "raise" : "chaal")}\"}}");
    public void PackFold() => socket?.Emit("pack_fold");
    public void RequestShow() => socket?.Emit("request_show");
    public void NextRound() => socket?.Emit("next_round");
    public void RefillChips() => socket?.Emit("refill_chips");

    public void LeaveTable()
    {
        if (timeoutCoroutine != null) StopCoroutine(timeoutCoroutine);
        socket?.Disconnect();
        Destroy(this);
    }
}
