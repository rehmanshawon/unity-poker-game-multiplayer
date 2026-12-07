using System;
using System.Collections.Generic;

public struct HandEvalResult : IComparable<HandEvalResult>
{
    public int Category; // 6=Trail, 5=PureSeq, 4=Seq, 3=Color, 2=Pair, 1=HighCard
    public string Name;
    public float[] Tiebreakers;

    public int CompareTo(HandEvalResult other)
    {
        if (Category != other.Category) return Category.CompareTo(other.Category);
        int len = Math.Max(Tiebreakers.Length, other.Tiebreakers.Length);
        for (int i = 0; i < len; i++)
        {
            float a = i < Tiebreakers.Length ? Tiebreakers[i] : 0f;
            float b = i < other.Tiebreakers.Length ? other.Tiebreakers[i] : 0f;
            if (Math.Abs(a - b) > 0.001f) return a.CompareTo(b);
        }
        return 0;
    }
}

/// <summary>
/// Authentic 3-Card Indian Poker (Teen Patti) hand evaluator.
/// Card codes: suit * 100 + rank (suit 1..4, rank 2..14 where 14 = Ace).
/// </summary>
public static class TeenPattiHandEvaluator
{
    public static HandEvalResult Evaluate(int[] cards)
    {
        if (cards == null || cards.Length != 3)
        {
            return new HandEvalResult { Category = 0, Name = "", Tiebreakers = new float[0] };
        }

        int[] ranks = { cards[0] % 100, cards[1] % 100, cards[2] % 100 };
        Array.Sort(ranks);
        Array.Reverse(ranks);

        int s0 = cards[0] / 100;
        int s1 = cards[1] / 100;
        int s2 = cards[2] / 100;
        bool isFlush = (s0 == s1) && (s1 == s2);

        bool isSequence = false;
        float seqScore = 0f;
        if (ranks[0] == 14 && ranks[1] == 13 && ranks[2] == 12)
        {
            isSequence = true;
            seqScore = 14f;
        }
        else if (ranks[0] == 14 && ranks[1] == 3 && ranks[2] == 2)
        {
            isSequence = true;
            seqScore = 13.5f; // A-2-3 is 2nd highest straight in Teen Patti
        }
        else if (ranks[0] - 1 == ranks[1] && ranks[1] - 1 == ranks[2])
        {
            isSequence = true;
            seqScore = ranks[0];
        }

        bool isTrail = ranks[0] == ranks[1] && ranks[1] == ranks[2];
        bool isPair = !isTrail && (ranks[0] == ranks[1] || ranks[1] == ranks[2] || ranks[0] == ranks[2]);

        if (isTrail)
        {
            return new HandEvalResult { Category = 6, Name = "TRAIL (THREE OF A KIND)", Tiebreakers = new float[] { ranks[0] } };
        }
        if (isFlush && isSequence)
        {
            return new HandEvalResult { Category = 5, Name = "PURE SEQUENCE", Tiebreakers = new float[] { seqScore } };
        }
        if (isSequence)
        {
            return new HandEvalResult { Category = 4, Name = "SEQUENCE", Tiebreakers = new float[] { seqScore } };
        }
        if (isFlush)
        {
            return new HandEvalResult { Category = 3, Name = "COLOR (FLUSH)", Tiebreakers = new float[] { ranks[0], ranks[1], ranks[2] } };
        }
        if (isPair)
        {
            int pairRank = ranks[0] == ranks[1] ? ranks[0] : ranks[1];
            int kicker = ranks[0] == ranks[1] ? ranks[2] : (ranks[1] == ranks[2] ? ranks[0] : ranks[1]);
            return new HandEvalResult { Category = 2, Name = "PAIR", Tiebreakers = new float[] { pairRank, kicker } };
        }

        return new HandEvalResult { Category = 1, Name = "HIGH CARD", Tiebreakers = new float[] { ranks[0], ranks[1], ranks[2] } };
    }

    public static List<int> CreateShuffledDeck()
    {
        List<int> deck = new List<int>(52);
        for (int suit = 1; suit <= 4; suit++)
        {
            for (int rank = 2; rank <= 14; rank++)
            {
                deck.Add(suit * 100 + rank);
            }
        }

        for (int i = deck.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            int tmp = deck[i];
            deck[i] = deck[j];
            deck[j] = tmp;
        }
        return deck;
    }
}
