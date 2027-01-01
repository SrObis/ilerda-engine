namespace Ilerda;

/// <summary>
/// Posicions de referència del Chess Programming Wiki. Si alguna falla, el generador
/// de moviments té un error: no té sentit continuar amb la cerca fins que passi tot.
/// </summary>
public static class PerftSuite
{
    static readonly (string name, string fen, ulong[] nodes)[] Cases =
    {
        ("Inicial", Position.StartFen, new ulong[] { 20, 400, 8902, 197281 }),
        ("Kiwipete", "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1", new ulong[] { 48, 2039, 97862 }),
        ("Posició 3", "8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - - 0 1", new ulong[] { 14, 191, 2812, 43238 }),
        ("Posició 4", "r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq - 0 1", new ulong[] { 6, 264, 9467 }),
        ("Posició 5", "rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8", new ulong[] { 44, 1486, 62379 }),
        ("Posició 6", "r4rk1/1pp1qppp/p1np1n2/2b1p1B1/2B1P1b1/P1NP1N2/1PP1QPPP/R4RK1 w - - 0 10", new ulong[] { 46, 2079, 89890 }),
    };

    /// <summary>Recorre l'arbre comprovant que la clau incremental coincideix amb la recalculada.</summary>
    static bool KeysConsistent(Position pos, int depth)
    {
        if (depth == 0) return true;
        Span<int> moves = stackalloc int[320];
        int n = MoveGen.Generate(pos, moves);
        ulong before = pos.Key;
        if (!pos.InCheck())
        {
            pos.MakeNullMove();
            bool nullOk = pos.Key == pos.ComputeKey();
            pos.UnmakeNullMove();
            if (!nullOk || pos.Key != before) return false;
        }
        for (int i = 0; i < n; i++)
        {
            if (!pos.MakeMove(moves[i])) continue;
            bool ok = pos.Key == pos.ComputeKey() && KeysConsistent(pos, depth - 1);
            pos.UnmakeMove();
            if (!ok || pos.Key != before) return false;
        }
        return true;
    }

    /// <summary>
    /// Signatura de la versió: nodes de `bench 12` amb un sol fil. Si canvia sense haver tocat la cerca
    /// a propòsit (refactor, optimització de velocitat), hi ha un error. Quan es canvia la cerca o la xarxa,
    /// s'actualitza aquest valor amb la sortida de `bench`.
    /// </summary>
    public const long ExpectedBench = 605_367;
    const int BenchDepth = 12;

    /// <summary>
    /// Comprova, amb xarxes aleatòries (sense i amb buckets de rei), que l'acumulador incremental (jugades, desfer,
    /// canvis de bucket o de mirall del rei) coincideix amb el calculat de zero des del FEN.
    /// </summary>
    public static bool RunNnueCheck(Action<string> output)
    {
        bool ok = true;
        foreach (var (ib, mirall) in new[] { (1, false), (1, true), (10, false) })
        {
            Nnue.LoadSynthetic(ib, 32, 1234 + ib, mirall);
            var rng = new Random(77 + ib);
            long checks = 0, refreshes = 0, bad = 0;
            var moves = new int[320];
            for (int g = 0; g < 150 && bad == 0; g++)
            {
                var pos = new Position();
                pos.SetFen(Position.StartFen);
                for (int ply = 0; ply < 160; ply++)
                {
                    int n = MoveGen.Generate(pos, moves);
                    int made = 0;
                    for (int tries = 0; tries < 40 && made == 0; tries++)
                    {
                        int m = moves[rng.Next(n)];
                        bool king = pos.Board[MoveGen.From(m)] % 6 == Pc.King;
                        if (pos.MakeMove(m)) { made = 1; if (king) refreshes++; }
                    }
                    if (made == 0) break;
                    // De tant en tant, es fan i desfan jugades abans de comparar (pila d'acumuladors i desfer).
                    if (rng.Next(4) == 0)
                    {
                        int n2 = MoveGen.Generate(pos, moves);
                        for (int t = 0; t < 10; t++)
                        {
                            int m2 = moves[rng.Next(n2)];
                            if (pos.MakeMove(m2)) { _ = pos.Acc[0]; pos.UnmakeMove(); break; }
                        }
                    }
                    var inc = pos.Acc.ToArray();
                    var full = new Position();
                    full.SetFen(DataGen.Fen(pos));
                    var fresh = full.Acc;
                    checks++;
                    for (int i = 0; i < inc.Length; i++) if (inc[i] != fresh[i]) { bad++; break; }
                    if (bad > 0) { output($"FAIL acumulador (buckets d'entrada {ib}): {DataGen.Fen(pos)}"); break; }
                }
            }
            output($"{(bad == 0 ? "OK  " : "FAIL")} acumulador incremental amb {ib} bucket(s) d'entrada: {checks} posicions, {refreshes} jugades de rei");
            ok &= bad == 0;
        }
        Nnue.LoadEmbedded();
        return ok;
    }

    /// <summary>Retorna true si el total de nodes del bench coincideix amb <see cref="ExpectedBench"/>.</summary>
    public static bool RunBench(Action<string> output)
    {
        var searcher = new Searcher();
        long got = Uci.RunBench(searcher, BenchDepth);
        bool pass = got == ExpectedBench;
        output($"{(pass ? "OK  " : "FAIL")} bench {BenchDepth}: {got} nodes (esperat {ExpectedBench})");
        return pass;
    }

    /// <summary>Retorna true si tots els recomptes coincideixen.</summary>
    public static bool Run(Action<string> output)
    {
        bool ok = true;
        foreach (var (name, fen, expected) in Cases)
        {
            var pos = new Position();
            for (int d = 1; d <= expected.Length; d++)
            {
                pos.SetFen(fen);
                ulong got = Perft.Run(pos, d);
                bool pass = got == expected[d - 1];
                ok &= pass;
                output($"{(pass ? "OK  " : "FAIL")} {name} profunditat {d}: {got} (esperat {expected[d - 1]})");
            }
            pos.SetFen(fen);
            bool keysOk = KeysConsistent(pos, 3);
            ok &= keysOk;
            output($"{(keysOk ? "OK  " : "FAIL")} {name} clau Zobrist incremental");
        }
        return ok;
    }
}
