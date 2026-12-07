using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Local offline 4-seat Teen Patti controller ("Play with AI" mode & fallback table).
/// Seats human at Seat 0 and 3 AI Bots at Seats 1-3 with 1.2s decision timing.
/// </summary>
public class LocalTeenPattiController : MonoBehaviour, ITeenPattiGameController
{
    private const int BootAmount = 20;
    private const int InitialChips = 2000;
    private static readonly string[] BotNames = { "Aarav (AI)", "Priya (AI)", "Vikram (AI)" };

    private TeenPattiUIManager ui;
    private RoomState state;
    private Coroutine botCoroutine;

    public bool IsMultiplayer => false;
    public int LocalSeatIndex => 0;

    public void Initialize(TeenPattiUIManager uiManager, string playerName)
    {
        ui = uiManager;

        state = new RoomState
        {
            roomId = "local_ai_table",
            phase = "playing",
            countdown = 0,
            pot = 0,
            currentStake = BootAmount,
            activeTurnSeat = 0,
            winnerSeat = -1,
            winReason = "",
            message = "Solo vs AI Table Ready!",
            seats = new SeatState[4]
        };

        for (int i = 0; i < 4; i++)
        {
            state.seats[i] = new SeatState
            {
                seatIndex = i,
                id = i == 0 ? "local_human" : $"local_bot_{i}",
                name = i == 0 ? playerName : BotNames[i - 1],
                isAI = i != 0,
                chips = InitialChips,
                isReady = true,
                isOccupied = true,
                isBlind = true,
                hasPacked = false,
                cards = new int[3],
                handRank = ""
            };
        }

        StartRound();
    }

    public void StartNow() => StartRound();

    public void SeeCards()
    {
        if (state.phase != "playing") return;
        SeatState human = state.seats[0];
        if (human.hasPacked) return;

        human.isBlind = false;
        HandEvalResult eval = TeenPattiHandEvaluator.Evaluate(human.cards);
        human.handRank = eval.Name;
        state.message = $"{human.name} saw their cards ({eval.Name}).";
        ui.RenderRoom(state, false, human.cards, eval.Name);
    }

    public void PlaceBet(bool isRaise)
    {
        if (state.phase != "playing" || state.activeTurnSeat != 0) return;
        SeatState human = state.seats[0];
        if (human.hasPacked) return;

        if (isRaise)
        {
            state.currentStake = Mathf.Min(BootAmount * 16, state.currentStake * 2);
        }

        int cost = human.isBlind ? state.currentStake : state.currentStake * 2;
        int paid = Mathf.Min(human.chips, cost);
        human.chips -= paid;
        state.pot += paid;
        state.message = $"{human.name} {(human.isBlind ? "bet Blind" : (isRaise ? "Raised" : "Chaal"))} ${paid}.";
        AdvanceTurn();
    }

    public void PackFold()
    {
        if (state.phase != "playing" || state.activeTurnSeat != 0) return;
        SeatState human = state.seats[0];
        if (human.hasPacked) return;

        human.hasPacked = true;
        state.message = $"{human.name} packed.";
        AdvanceTurn();
    }

    public void RequestShow()
    {
        if (state.phase != "playing" || state.activeTurnSeat != 0) return;
        List<SeatState> active = GetActiveSeats();
        if (active.Count != 2) return;

        SeatState human = state.seats[0];
        int cost = human.isBlind ? state.currentStake : state.currentStake * 2;
        int paid = Mathf.Min(human.chips, cost);
        human.chips -= paid;
        state.pot += paid;
        ResolveShowdown(0);
    }

    public void NextRound()
    {
        if (state.phase == "showdown")
        {
            StartRound();
        }
    }

    public void RefillChips()
    {
        state.seats[0].chips += 1000;
        ui.RenderRoom(state, state.phase == "showdown", state.seats[0].isBlind ? null : state.seats[0].cards, state.seats[0].handRank);
    }

    public void LeaveTable()
    {
        if (botCoroutine != null) StopCoroutine(botCoroutine);
        Destroy(this);
    }

    private void StartRound()
    {
        if (botCoroutine != null)
        {
            StopCoroutine(botCoroutine);
            botCoroutine = null;
        }

        List<int> deck = TeenPattiHandEvaluator.CreateShuffledDeck();
        int deckIdx = 0;

        state.phase = "playing";
        state.pot = 0;
        state.currentStake = BootAmount;
        state.winnerSeat = -1;
        state.winReason = "";
        state.activeTurnSeat = 0;

        for (int i = 0; i < 4; i++)
        {
            SeatState s = state.seats[i];
            if (s.chips < BootAmount) s.chips += 1000;
            s.chips -= BootAmount;
            state.pot += BootAmount;
            s.isBlind = true;
            s.hasPacked = false;
            s.cards = new[] { deck[deckIdx++], deck[deckIdx++], deck[deckIdx++] };
            s.handRank = "";
        }

        state.message = "New round dealt! Bet Blind or See Cards.";
        ui.RenderRoom(state, false, null, "");
    }

    private List<SeatState> GetActiveSeats()
    {
        List<SeatState> list = new List<SeatState>();
        foreach (SeatState s in state.seats)
        {
            if (s.isOccupied && !s.hasPacked) list.Add(s);
        }
        return list;
    }

    private void AdvanceTurn()
    {
        List<SeatState> active = GetActiveSeats();
        if (active.Count <= 1)
        {
            SeatState winner = active.Count == 1 ? active[0] : state.seats[0];
            FinishHand(winner.seatIndex, "Last Player Standing");
            return;
        }

        for (int offset = 1; offset <= 4; offset++)
        {
            SeatState cand = state.seats[(state.activeTurnSeat + offset) % 4];
            if (cand.isOccupied && !cand.hasPacked)
            {
                state.activeTurnSeat = cand.seatIndex;
                break;
            }
        }

        SeatState human = state.seats[0];
        ui.RenderRoom(state, false, human.isBlind ? null : human.cards, human.handRank);

        if (state.seats[state.activeTurnSeat].isAI)
        {
            if (botCoroutine != null) StopCoroutine(botCoroutine);
            botCoroutine = StartCoroutine(BotTurnRoutine(state.activeTurnSeat));
        }
    }

    private IEnumerator BotTurnRoutine(int seatIdx)
    {
        yield return new WaitForSeconds(1.2f);
        if (state.phase != "playing" || state.activeTurnSeat != seatIdx) yield break;

        SeatState bot = state.seats[seatIdx];
        HandEvalResult eval = TeenPattiHandEvaluator.Evaluate(bot.cards);
        List<SeatState> active = GetActiveSeats();

        if (bot.isBlind && Random.value < 0.45f)
        {
            bot.isBlind = false;
        }

        if (!bot.isBlind && eval.Category == 1 && eval.Tiebreakers[0] < 10f &&
            state.currentStake >= BootAmount * 2 && Random.value < 0.55f)
        {
            bot.hasPacked = true;
            state.message = $"{bot.name} packed.";
            AdvanceTurn();
            yield break;
        }

        if (active.Count == 2 && (eval.Category >= 2 || state.pot >= BootAmount * 12) && Random.value < 0.35f)
        {
            int showCost = bot.isBlind ? state.currentStake : state.currentStake * 2;
            int paid = Mathf.Min(bot.chips, showCost);
            bot.chips -= paid;
            state.pot += paid;
            ResolveShowdown(bot.seatIndex);
            yield break;
        }

        bool raise = eval.Category >= 3 && state.currentStake < BootAmount * 8 && Random.value < 0.35f;
        if (raise)
        {
            state.currentStake = Mathf.Min(BootAmount * 16, state.currentStake * 2);
        }

        int bet = bot.isBlind ? state.currentStake : state.currentStake * 2;
        int paidBet = Mathf.Min(bot.chips, bet);
        bot.chips -= paidBet;
        state.pot += paidBet;
        state.message = $"{bot.name} {(bot.isBlind ? "bet Blind" : (raise ? "Raised" : "Chaal"))} ${paidBet}.";
        AdvanceTurn();
    }

    private void ResolveShowdown(int requesterSeat)
    {
        List<SeatState> active = GetActiveSeats();
        if (active.Count < 2) return;

        SeatState best = active[0];
        HandEvalResult bestEval = TeenPattiHandEvaluator.Evaluate(best.cards);

        for (int i = 1; i < active.Count; i++)
        {
            HandEvalResult candEval = TeenPattiHandEvaluator.Evaluate(active[i].cards);
            if (candEval.CompareTo(bestEval) > 0)
            {
                best = active[i];
                bestEval = candEval;
            }
        }

        FinishHand(best.seatIndex, $"Show by {state.seats[requesterSeat].name}");
    }

    private void FinishHand(int winnerSeatIdx, string reason)
    {
        state.phase = "showdown";
        state.activeTurnSeat = -1;
        state.winnerSeat = winnerSeatIdx;
        state.winReason = reason;

        foreach (SeatState s in state.seats)
        {
            if (s.isOccupied && !s.hasPacked)
            {
                s.handRank = TeenPattiHandEvaluator.Evaluate(s.cards).Name;
            }
        }

        SeatState winner = state.seats[winnerSeatIdx];
        winner.chips += state.pot;
        state.message = $"{winner.name} wins ${state.pot} ({reason} - {winner.handRank})!";
        ui.RenderRoom(state, true, state.seats[0].cards, state.seats[0].handRank);
    }
}
