using System.Numerics;

namespace Belote.Engine;

/// <summary>
/// Endgame search over the bot's information sets, against the "strategy fusion" error of solving sampled deals one by
/// one: there the bot plays every deal as if it saw the opponent's cards, so later choices that depend on knowing them
/// look free. Here all possible deals ("worlds", with weights) are searched together:
/// <list type="bullet">
/// <item>at my turn I choose <b>one</b> card for all worlds I cannot tell apart (best weighted average);</item>
/// <item>at the opponent's turn it plays, in each world, the card that is worst for me; after a card is seen, only the
/// worlds where that card could have been played continue together (what I can tell apart from then on).</item>
/// </list>
/// The value of a world is a leaf function of the final card points and tricks (the real score is not additive), so
/// points are carried down the tree; they are the same for every world of a subtree, because the cards played on the way
/// are seen by both. Exact for a few tricks (cost grows fast); pure, deterministic, reusable, not thread-safe.
/// </summary>
public sealed class InfoSetSearch
{
    /// <summary>My value in <paramref name="world"/> when the rest of the hand gave these card points and tricks.</summary>
    public delegate double Leaf(int world, int myPoints, int oppPoints, int myTricks, int oppTricks);

    private readonly int[] _pts = new int[24];
    private readonly int[] _str = new int[24];
    private readonly int[] _suit = new int[24];
    private readonly bool[] _isTrump = new bool[24];
    private readonly uint[] _suitMask = new uint[4];
    private int _trumpSuit;
    private int _lastBonus;
    private uint[] _opp = [];
    private double[] _weight = [];
    private Leaf _leaf = null!;

    /// <summary>Positions evaluated by the last <see cref="Evaluate"/> (tests / tuning).</summary>
    public long Nodes { get; private set; }

    private readonly record struct Acc(int MyPoints, int OppPoints, int MyTricks, int OppTricks);

    /// <summary>
    /// Weighted average value of playing each of <paramref name="candidates"/> now (I am to act: leading, or answering the
    /// opponent's <paramref name="led"/>), over <paramref name="worlds"/> = possible current hands of the opponent.
    /// Points and tricks given to the leaf count from now on (the led card included when this trick is won).
    /// </summary>
    public double[] Evaluate(IReadOnlyList<Card> myHand, IReadOnlyList<IReadOnlyList<Card>> worlds, IReadOnlyList<double> weights,
        Card? led, IReadOnlyList<Card> candidates, Suit? trump, RuleSet rules, Leaf leaf)
    {
        _trumpSuit = trump is { } t ? (int)t : -1;
        _lastBonus = rules.LastTrickBonus;
        Array.Clear(_suitMask);
        foreach (var c in Deck.Standard24)
        {
            var i = Index(c);
            _pts[i] = CardValues.Points(c, trump, rules);
            _str[i] = CardValues.Strength(c, trump);
            _suit[i] = (int)c.Suit;
            _isTrump[i] = c.Suit == trump;
            _suitMask[(int)c.Suit] |= 1u << i;
        }
        _opp = worlds.Select(Mask).ToArray();
        _weight = [.. weights];
        _leaf = leaf;
        Nodes = 0;

        var my = Mask(myHand);
        var all = Enumerable.Range(0, worlds.Count).ToArray();
        var ledIndex = led is { } l ? Index(l) : -1;
        var result = new double[candidates.Count];
        var weightSum = _weight.Sum();
        for (var i = 0; i < candidates.Count; i++)
        {
            var values = Play(my, all, Index(candidates[i]), ledIndex, default);
            var sum = 0.0;
            for (var j = 0; j < all.Length; j++) sum += _weight[all[j]] * values[j];
            result[i] = weightSum > 0 ? sum / weightSum : sum;
        }
        return result;
    }

    private static int Index(Card c) => DoubleDummySolver.Index(c);

    private static uint Mask(IEnumerable<Card> cards)
    {
        uint m = 0;
        foreach (var c in cards) m |= 1u << Index(c);
        return m;
    }

    /// <summary>I play <paramref name="card"/>: leading (then the opponent answers) or answering its <paramref name="led"/>.</summary>
    private double[] Play(uint my, int[] ws, int card, int led, Acc acc)
    {
        my &= ~(1u << card);
        return led < 0 ? OppTurn(my, ws, card, acc) : Resolve(led, card, leaderIsMe: false, my, ws, acc);
    }

    /// <summary>My turn: one card for all <paramref name="ws"/> (I cannot tell them apart).</summary>
    private double[] MyTurn(uint my, int[] ws, int led, Acc acc)
    {
        Nodes++;
        var legal = led < 0 ? my : Legal(my, led);
        double[]? best = null;
        var bestScore = double.NegativeInfinity;
        for (var b = legal; b != 0; b &= b - 1)
        {
            var values = Play(my, ws, BitOperations.TrailingZeroCount(b), led, acc);
            var score = 0.0;
            for (var j = 0; j < ws.Length; j++) score += _weight[ws[j]] * values[j];
            if (best is null || score > bestScore + 1e-12)
            {
                best = values;
                bestScore = score;
            }
        }
        return best!;
    }

    /// <summary>
    /// The opponent's turn: in each world it plays the card worst for me. The worlds where a card could be played go on
    /// together after it (I see the card, nothing else).
    /// </summary>
    private double[] OppTurn(uint my, int[] ws, int led, Acc acc)
    {
        Nodes++;
        var result = new double[ws.Length];
        Array.Fill(result, double.PositiveInfinity);
        uint union = 0;
        var legal = new uint[ws.Length];
        for (var j = 0; j < ws.Length; j++)
        {
            legal[j] = led < 0 ? _opp[ws[j]] : Legal(_opp[ws[j]], led);
            union |= legal[j];
        }
        var positions = new List<int>(ws.Length);
        for (var b = union; b != 0; b &= b - 1)
        {
            var c = BitOperations.TrailingZeroCount(b);
            var bit = 1u << c;
            positions.Clear();
            for (var j = 0; j < ws.Length; j++)
                if ((legal[j] & bit) != 0) positions.Add(j);
            var sub = new int[positions.Count];
            for (var j = 0; j < sub.Length; j++)
            {
                sub[j] = ws[positions[j]];
                _opp[sub[j]] &= ~bit;
            }
            var values = led < 0 ? MyTurn(my, sub, c, acc) : Resolve(led, c, leaderIsMe: true, my, sub, acc);
            foreach (var w in sub) _opp[w] |= bit;
            for (var j = 0; j < sub.Length; j++)
                if (values[j] < result[positions[j]]) result[positions[j]] = values[j];
        }
        return result;
    }

    /// <summary>A trick is complete: score it, then the winner leads (or the hand ends).</summary>
    private double[] Resolve(int lead, int response, bool leaderIsMe, uint my, int[] ws, Acc acc)
    {
        var responseWins = _suit[response] == _suit[lead] ? _str[response] > _str[lead] : _isTrump[response] && !_isTrump[lead];
        var iWin = leaderIsMe ? !responseWins : responseWins;
        var points = _pts[lead] + _pts[response] + (my == 0 ? _lastBonus : 0);
        acc = iWin
            ? acc with { MyPoints = acc.MyPoints + points, MyTricks = acc.MyTricks + 1 }
            : acc with { OppPoints = acc.OppPoints + points, OppTricks = acc.OppTricks + 1 };
        if (my == 0)
        {
            var leafValues = new double[ws.Length];
            for (var j = 0; j < ws.Length; j++)
                leafValues[j] = _leaf(ws[j], acc.MyPoints, acc.OppPoints, acc.MyTricks, acc.OppTricks);
            return leafValues;
        }
        return iWin ? MyTurn(my, ws, -1, acc) : OppTurn(my, ws, -1, acc);
    }

    /// <summary>Follow suit (overtrump when trump is led); no suit → trump; else any (two players: the lead is the card to beat).</summary>
    private uint Legal(uint hand, int lead)
    {
        var follow = hand & _suitMask[_suit[lead]];
        if (follow != 0)
        {
            if (!_isTrump[lead]) return follow;
            uint higher = 0;
            for (var b = follow; b != 0; b &= b - 1)
            {
                var i = BitOperations.TrailingZeroCount(b);
                if (_str[i] > _str[lead]) higher |= 1u << i;
            }
            return higher != 0 ? higher : follow;
        }
        if (_trumpSuit < 0) return hand;
        var trumps = hand & _suitMask[_trumpSuit];
        return trumps != 0 ? trumps : hand;
    }
}
