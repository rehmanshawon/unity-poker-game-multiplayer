using System;

[Serializable]
public class SeatState
{
    public int seatIndex;
    public string id;
    public string name;
    public bool isAI;
    public int chips;
    public bool isReady;
    public bool isOccupied;
    public bool isBlind;
    public bool hasPacked;
    public int[] cards;
    public string handRank;
}

[Serializable]
public class RoomState
{
    public string roomId;
    public string phase; // "lobby" | "playing" | "showdown"
    public int countdown;
    public int pot;
    public int currentStake;
    public int activeTurnSeat;
    public int winnerSeat;
    public string winReason;
    public string message;
    public SeatState[] seats;
}

[Serializable]
public class YourCardsPayload
{
    public int[] cards;
    public string rankName;
}

public interface ITeenPattiGameController
{
    bool IsMultiplayer { get; }
    int LocalSeatIndex { get; }
    void StartNow();
    void SeeCards();
    void PlaceBet(bool isRaise);
    void PackFold();
    void RequestShow();
    void NextRound();
    void RefillChips();
    void LeaveTable();
}
