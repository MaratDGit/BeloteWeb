using System.Numerics;

namespace Belote.Engine;

/// <summary>
/// Exact solver for the rest of a hand when both hands are known ("double dummy"): every possible sequence of moves is
/// considered (minimax with memoization, both sides play perfectly). Returns the card points the bot ("me") still takes,
/// last-trick bonus included. Card points are zero-sum, so maximizing them is the same as minimizing the opponent's.
/// Reusable: <see cref="Setup"/> once per imagined deal, then any number of evaluations. Not thread-safe.
/// </summary>
public sealed class DoubleDummySolver
{
    private const int MaxCards = 18; // 9 + 9

    private readonly int[] _pts = new int[MaxCards];
    private readonly int[] _str = new int[MaxCards];
    private readonly int[] _suit = new int[MaxCards];
    private readonly bool[] _isTrump = new bool[MaxCards];
    private readonly uint[] _suitMask = new uint[4];
    private readonly int[] _localOf = new int[24];
    private readonly short[] _memo = new short[1 << (MaxCards + 1)];
    private readonly int[] _stamp = new int[1 << (MaxCards + 1)];
    private int _gen;
    private int _n;
    private int _trumpSuit;
    private int _lastBonus;
    private Suit? _trump;
    private RuleSet _rules = RuleSet.Default;

    /// <summary>Local bit mask of the bot's cards.</summary>
    public uint Mine { get; private set; }
    /// <summary>Local bit mask of the opponent's cards.</summary>
    public uint Theirs { get; private set; }
    /// <summary>Number of positions evaluated since the last Setup (for tests / tuning).</summary>
    public long Nodes { get; private set; }

    public void Setup(IEnumerable<Card> mine, IEnumerable<Card> theirs, Suit? trump, RuleSet rules)
    {
        _n = 0;
        _trump = trump;
        _rules = rules;
        _trumpSuit = trump is { } t ? (int)t : -1;
        _lastBonus = rules.LastTrickBonus;
        Array.Fill(_localOf, -1);
        Array.Clear(_suitMask);
        uint m = 0, o = 0;
        foreach (var c in mine) m |= Add(c);
        foreach (var c in theirs) o |= Add(c);
        Mine = m;
        Theirs = o;
        Nodes = 0;
        if (++_gen == int.MaxValue)
        {
            Array.Clear(_stamp);
            _gen = 1;
        }
    }

    private uint Add(Card c)
    {
        if (_n >= MaxCards) throw new InvalidOperationException("Too many cards for the solver.");
        var i = _n++;
        _pts[i] = CardValues.Points(c, _trump, _rules);
        _str[i] = CardValues.Strength(c, _trump);
        _suit[i] = (int)c.Suit;
        _isTrump[i] = c.Suit == _trump;
        _localOf[Index(c)] = i;
        _suitMask[(int)c.Suit] |= 1u << i;
        return 1u << i;
    }

    public static int Index(Card c) => (int)c.Suit * 6 + (int)c.Rank;

    public uint Bit(Card c) => _localOf[Index(c)] is var i and >= 0 ? 1u << i : throw new ArgumentException($"{c} is not in play.");

    /// <summary>Total card points left in both hands plus the last-trick bonus.</summary>
    public int PointsInPlay()
    {
        var sum = 0;
        for (var i = 0; i < _n; i++) sum += _pts[i];
        return sum + (_n > 0 ? _lastBonus : 0);
    }

    /// <summary>Encoded outcome: <c>points * 16 + tricks</c> (see the class remarks).</summary>
    public const int TrickUnit = 1, PointUnit = 16;

    public static int PointsOf(int outcome) => outcome / PointUnit;
    public static int TricksOf(int outcome) => outcome % PointUnit;

    /// <summary>My remaining points if I lead <paramref name="card"/> now and both play perfectly afterwards.</summary>
    public int ValueOfLead(Card card) => PointsOf(OutcomeOfLead(card));

    /// <summary>My remaining points (this trick included) if I answer the opponent's <paramref name="led"/> with <paramref name="card"/>.</summary>
    public int ValueOfResponse(Card led, Card card) => PointsOf(OutcomeOfResponse(led, card));

    /// <summary>My remaining points from a trick boundary.</summary>
    public int Solve(uint me, uint them, bool meLeads) => PointsOf(SolveOutcome(me, them, meLeads));

    /// <summary>Encoded outcome (points and tricks I still take) if I lead <paramref name="card"/> now.</summary>
    public int OutcomeOfLead(Card card)
    {
        var l = _localOf[Index(card)];
        var me = Mine & ~(1u << l);
        var last = me == 0;
        var worst = int.MaxValue;
        for (var b = Legal(Theirs, _suit[l], _str[l], _isTrump[l]); b != 0; b &= b - 1)
        {
            var r = BitOperations.TrailingZeroCount(b);
            var pts = _pts[l] + _pts[r] + (last ? _lastBonus : 0);
            var theyWin = Beats(r, _suit[l], _str[l], _isTrump[l]);
            var v = (theyWin ? 0 : pts * PointUnit + TrickUnit) + SolveOutcome(me, Theirs & ~(1u << r), !theyWin);
            if (v < worst) worst = v;
        }
        return worst;
    }

    /// <summary>Encoded outcome (this trick included) if I answer the opponent's <paramref name="led"/> with <paramref name="card"/>.</summary>
    public int OutcomeOfResponse(Card led, Card card)
    {
        var r = _localOf[Index(card)];
        var me = Mine & ~(1u << r);
        var ledPts = CardValues.Points(led, _trump, _rules);
        var ledStr = CardValues.Strength(led, _trump);
        var ledTrump = led.Suit == _trump;
        var pts = ledPts + _pts[r] + (me == 0 ? _lastBonus : 0);
        var iWin = Beats(r, (int)led.Suit, ledStr, ledTrump);
        return (iWin ? pts * PointUnit + TrickUnit : 0) + SolveOutcome(me, Theirs, iWin);
    }

    /// <summary>Encoded outcome (points and tricks I still take) from a trick boundary.</summary>
    public int SolveOutcome(uint me, uint them, bool meLeads)
    {
        if (me == 0) return 0;
        var key = (int)(((me | them) << 1) | (meLeads ? 1u : 0u));
        if (_stamp[key] == _gen) return _memo[key];
        Nodes++;
        var last = BitOperations.PopCount(me) == 1;
        int best;
        if (meLeads)
        {
            best = int.MinValue;
            for (var a = me; a != 0; a &= a - 1)
            {
                var l = BitOperations.TrailingZeroCount(a);
                var worst = int.MaxValue;
                for (var b = Legal(them, _suit[l], _str[l], _isTrump[l]); b != 0; b &= b - 1)
                {
                    var r = BitOperations.TrailingZeroCount(b);
                    var pts = _pts[l] + _pts[r] + (last ? _lastBonus : 0);
                    var theyWin = Beats(r, _suit[l], _str[l], _isTrump[l]);
                    var v = (theyWin ? 0 : pts * PointUnit + TrickUnit) + SolveOutcome(me & ~(1u << l), them & ~(1u << r), !theyWin);
                    if (v < worst) worst = v;
                    if (worst <= best) break; // this lead cannot be better than one already found
                }
                if (worst > best) best = worst;
            }
        }
        else
        {
            best = int.MaxValue;
            for (var a = them; a != 0; a &= a - 1)
            {
                var l = BitOperations.TrailingZeroCount(a);
                var mine = int.MinValue;
                for (var b = Legal(me, _suit[l], _str[l], _isTrump[l]); b != 0; b &= b - 1)
                {
                    var r = BitOperations.TrailingZeroCount(b);
                    var pts = _pts[l] + _pts[r] + (last ? _lastBonus : 0);
                    var iWin = Beats(r, _suit[l], _str[l], _isTrump[l]);
                    var v = (iWin ? pts * PointUnit + TrickUnit : 0) + SolveOutcome(me & ~(1u << r), them & ~(1u << l), iWin);
                    if (v > mine) mine = v;
                    if (mine >= best) break;
                }
                if (mine < best) best = mine;
            }
        }
        _stamp[key] = _gen;
        _memo[key] = (short)best;
        return best;
    }

    /// <summary>Follow suit (overtrump when trump is led); no suit → trump; else any. Two players: the lead is the card to beat.</summary>
    private uint Legal(uint hand, int leadSuit, int leadStr, bool leadTrump)
    {
        var follow = hand & _suitMask[leadSuit];
        if (follow != 0)
        {
            if (!leadTrump) return follow;
            uint higher = 0;
            for (var b = follow; b != 0; b &= b - 1)
            {
                var i = BitOperations.TrailingZeroCount(b);
                if (_str[i] > leadStr) higher |= 1u << i;
            }
            return higher != 0 ? higher : follow;
        }
        if (_trumpSuit < 0) return hand;
        var trumps = hand & _suitMask[_trumpSuit];
        return trumps != 0 ? trumps : hand;
    }

    private bool Beats(int r, int leadSuit, int leadStr, bool leadTrump) =>
        _suit[r] == leadSuit ? _str[r] > leadStr : _isTrump[r] && !leadTrump;
}
