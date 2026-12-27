using System.Diagnostics;

namespace Ilerda;

/// <summary>
/// Cerca negamax alfa-beta amb aprofundiment iteratiu, cerca de quiescència,
/// taula de transposició (Zobrist), detecció de repeticions, ordenació MVV-LVA i control de temps.
/// </summary>
public sealed class Searcher
{
    /// <summary>Interruptors i marges de la cerca, amb els valors adoptats a la 0.17.0. Els que valen 0 són idees provades i no adoptades (experimentals, apagades). Els comparteixen tots els fils.</summary>
    sealed class Tune
    {
        public int CapHist;       // 1: history de captures a l'ordenació
        public int ContHist = 1; // 1: history de continuació (jugada anterior i la d'abans) a l'ordenació
        public int LmrCut = 1; // reducció extra als nodes on s'espera un tall
        public int LmrCap;        // 1: es redueixen també les captures
        public int SeeQuiet = 12; // poda de tranquil·les que deixen material: SEE < -SeeQuiet * profunditat reduïda^2
        public int SeeCap = 80; // poda de captures perdedores: SEE < -SeeCap * profunditat
        public int HistPrune = 1000; // poda de tranquil·les amb mal history: history < -HistPrune * profunditat
        public int FutLmr;        // 1: futility amb la profunditat reduïda, també a més de 4 nivells
        public int QsFut;         // marge de futility a la quiescència
        public int QsCorr = 1; // 1: la quiescència fa servir l'avaluació corregida
        public int ProbCut = 200; // marge de ProbCut
        public int NullDeep = 1; // 1 o més: jugada nul·la amb més reducció (2 + NullDeep + profunditat / 3...)
        public int EvalScale = 100; // percentatge de l'avaluació de la xarxa (per provar xarxes entrenades amb una altra escala)
        public int MatScale;      // l'avaluació s'escala segons les peces que queden (25: de −16 % sense peces a +9 % amb totes)
        public int RfpSoft;       // 1: la poda per avaluació torna el punt mig entre l'avaluació i beta
        public int TtFail = 1; // 1: no es desa cap millor jugada quan cap no supera alfa
        public int PrunePawns = 1; // 1: les podes del bucle també es fan als finals de peons (0 = no, per por de zugzwang)
        public int CheckExt = 0; // 1: s'allarga cada escac; 0: només a l'horitzó
        public int HistBonus = 160; // bonus de history lineal: min(HistBonus * profunditat - HistBonus / 2, 1500); 0 = profunditat^2
        public int IirCut;        // 1: la reducció sense jugada de taula només als nodes PV i als de tall
        public int SingExt = 1; // 1: extensió doble si la jugada és molt singular, i negativa si no ho és i s'espera un tall
        public int ContLmr;       // 1: la reducció també mira el history de continuació
        public int RfpDepth = 6; // profunditat màxima de reverse futility
        public int AspDelta = 22; // mitja amplada inicial de la finestra d'aspiració
        public int CorrNp = 50; // % de la correcció per les peces de cada bàndol (0 = només la dels peons)
        public int QsEvas;        // 1: en escac, la quiescència mira totes les fugides i no pot "passar"
        public int QsSoft = 1; // 1: la quiescència torna la puntuació trobada, no el límit de la finestra
        public int TtEval = 1; // 1: la puntuació de la taula afina l'avaluació estàtica quan la cota és coherent
        public int Improving = 1; // 1: es poda i es redueix més si l'avaluació no millora respecte de dos plies enrere
        public int Fifty;         // 1: l'avaluació s'acosta a 0 a mesura que avança el comptador dels 50 moviments
        public int Razor = 300; // marge de razoring: Razor * (1 + profunditat^2)
        public int PcSee;         // 1: ProbCut només prova captures que poden guanyar prou material per arribar al llindar
        public int LmpDepth = 4; // profunditat màxima de la poda de jugades tardanes
        public int EvalHist;      // 1: el canvi d'avaluació que provoca una jugada tranquil·la n'ajusta el history
        public int Threat;        // ordenació: punts per treure una peça atacada per una de menys valor (i en contra per posar-l'hi)
        public int ChkOrd;        // ordenació: punts per a les tranquil·les que fan escac directe sense perdre material
        public int TtHist;        // 1: si la taula talla amb una jugada tranquil·la, aquesta puja al history
        public int Deeper;        // 1: després de LMR, la cerca completa s'allarga o s'escurça segons la puntuació
        public int CutCnt;        // 1: es redueix més si els nodes fills acostumen a tallar
        public int TtCap;         // 1: es redueixen més les tranquil·les si la jugada de la taula és una captura
        public int Prior;         // 1: bonus per a la jugada del rival que deixa una posició on res no supera alfa
        public int NmpCut = 1; // 1: jugada nul·la només als nodes on s'espera un tall
        public int NodeTm;        // temps segons l'esforç: % del temps òptim, multiplicat per (1,5 - fracció de nodes de la millor jugada); 0 = no
        public int ContCorr;      // % de la correcció segons les dues últimes jugades (0 = no)
        public int LmrAll;        // 1: també es redueixen (un nivell menys) les killers, els escacs i les fugides
    }
    readonly Tune T;

    const int Inf = 32000;
    const int Mate = 30000;

    Position _pos = null!;
    long _nodes;
    readonly Stopwatch _sw = new();
    long _limitMs;   // límit dur: la cerca s'atura encara que sigui a mitja iteració
    long _softMs;    // temps òptim (0 = no n'hi ha): no s'inicia cap iteració nova passat aquest temps, ajustat per l'estabilitat
    long _ponderBase; // ms ja gastats quan arriba "ponderhit": el rellotge de la jugada compta des d'aquí
    bool _stopped;
    int _rootBest;

    readonly TranspositionTable _tt;

    // Lazy SMP: el fil principal (_master == this) porta el temps i tria la jugada; els ajudants
    // cerquen la mateixa posició amb la taula de transposició compartida i s'aturen quan el principal acaba.
    readonly Searcher _master;
    int[]? _rootAllowed; // jugades de l'arrel permeses per les taules Syzygy (null = totes)
    readonly int _id;
    readonly List<Searcher> _helpers = new();
    int _threads = 1;
    volatile bool _halt;

    public Searcher() : this(new TranspositionTable(64), 0, null) { }

    Searcher(TranspositionTable tt, int id, Searcher? master)
    {
        _tt = tt;
        _id = id;
        _master = master ?? this;
        T = master?.T ?? new Tune();
    }

    // Ordenació de jugades tranquil·les: killers (2 per ply) i history [bàndol, des de, a].
    readonly int[] _killers = new int[128 * 2]; // [ply * 2 + i]
    readonly int[] _history = new int[2 * 64 * 64]; // [(bàndol * 64 + des de) * 64 + a]
    const int HistoryMax = 6000;

    // History de captures: [(peça que captura, amb color) * 64 + a] * 6 + peça capturada. Desempata entre
    // captures de valor semblant: les que solen tallar es proven abans.
    readonly int[] _capHist = new int[12 * 64 * 6];

    // History de continuació: [(peça * 64 + a) de la jugada anterior] * 768 + (peça * 64 + a) de la jugada. La mateixa taula
    // serveix per a la jugada del rival (un ply enrere) i per a la nostra d'abans (dos plies enrere).
    short[] _cont = Array.Empty<short>();
    readonly int[] _line = new int[130]; // (peça * 64 + a) de la jugada feta a cada ply de la línia actual, o -1 (jugada nul·la)
    const int MaxPly = 126;
    // Valor mitjà de cada peça en l'escala de la xarxa (mesurat traient peces de posicions igualades): un peó són uns 200.
    static readonly int[] NetValue = { 200, 680, 720, 950, 1500, 0 };
    readonly int[] _lineHist = new int[130]; // índex de _history de la jugada feta a cada ply, o -1 si no és tranquil·la
    readonly int[] _evals = new int[130];    // avaluació estàtica a cada ply (-Inf en escac)
    readonly int[] _cutCnt = new int[132];   // talls recents als nodes de cada ply

    // Reducció LMR segons profunditat i número de jugada: 0,75 + ln(d) * ln(m) / 2,22.
    int[] _lmr = BuildLmrTable(2.22); // [profunditat * 64 + jugada]
    int _lmrStart = 5;   // primera jugada (comptant des d'1) que es pot reduir
    int _lmrHist = 2500; // cada tants punts de history, la reducció baixa 1

    int _rfpMargin = 82;  // marge de reverse futility per nivell de profunditat (1000 = pràcticament desactivada)
    int _futMargin = 110; // marge de futility per nivell de profunditat
    int _singDepth = 7;   // profunditat mínima de l'extensió singular (1000 = desactivada)
    int _singMargin = 32; // marge de la cerca singular, en 1/16 de cp per nivell de profunditat
    readonly int[] _excl = new int[128]; // jugada exclosa a cada ply (cerca de verificació singular)
    int _iirDepth = 4;    // profunditat mínima de la reducció iterativa interna (1000 = desactivada)
    // Correcció de l'avaluació estàtica: per a cada estructura de peons es manté una mitjana mòbil de
    // (puntuació de la cerca - avaluació de la xarxa), en 1/CorrGrain de centipeó, i s'afegeix a l'avaluació.
    // Així la cerca compensa els errors sistemàtics de la xarxa en posicions que s'assemblen.
    const int CorrGrain = 256, CorrSize = 16384, CorrLimit = 100;
    readonly int[] _corr = new int[2 * CorrSize]; // [bàndol * CorrSize + índex]
    readonly int[] _corrNp = new int[4 * CorrSize]; // [(color de les peces * 2 + bàndol) * CorrSize + índex]
    readonly int[] _corrCont = new int[768 * 768]; // [(peça * 64 + a) de fa dos plies * 768 + el de la jugada del rival]
    readonly long[] _rootNodes = new long[64 * 64]; // nodes gastats en cada jugada de l'arrel [des de * 64 + a]
    int _tbProbeDepth = 1;  // profunditat mínima per sondejar les taules Syzygy
    bool _tbRoot = true;    // filtrar les jugades de l'arrel amb les taules (DTZ)
    int _tbProbeLimit = 7;  // nombre màxim de peces per sondejar
    const int TbWin = 20000; // puntuació de victòria per taules (per sota dels mats: Mate - 100)
    int _corrWeight = 50; // % de la correcció que s'aplica (0 = desactivada)
    int _softTime = 100;  // % del límit de temps passat el qual no s'inicia una iteració nova (100 = només el límit dur)

    // Gestió del temps: multiplicador del temps òptim segons quantes iteracions seguides
    // la millor jugada no ha canviat (0, 1, 2, 3, 4 o més). Jugada inestable: més temps; estable: menys.
    static readonly double[] StabilityScale = { 2.0, 1.4, 1.1, 0.9, 0.8 };

    static int[] BuildLmrTable(double divisor)
    {
        var t = new int[64 * 64];
        for (int d = 1; d < 64; d++)
            for (int m = 1; m < 64; m++)
                t[d * 64 + m] = (int)(0.75 + Math.Log(d) * Math.Log(m) / divisor);
        return t;
    }

    /// <summary>Paràmetres afinables per UCI (per provar variants sense recompilar). Retorna false si no el coneix.</summary>
    public bool SetOption(string name, int value)
    {
        switch (name.ToLowerInvariant())
        {
            case "lmrdiv": _lmr = BuildLmrTable(Math.Clamp(value, 50, 1000) / 100.0); return true;
            case "lmrstart": _lmrStart = Math.Clamp(value, 2, 20); return true;
            case "lmrhist": _lmrHist = Math.Clamp(value, 100, 100000); return true;
            case "rfpmargin": _rfpMargin = Math.Clamp(value, 0, 1000); return true;
            case "futmargin": _futMargin = Math.Clamp(value, 0, 1000); return true;
            case "singdepth": _singDepth = Math.Clamp(value, 2, 1000); return true;
            case "singmargin": _singMargin = Math.Clamp(value, 0, 512); return true;
            case "iirdepth": _iirDepth = Math.Clamp(value, 2, 1000); return true;
            case "syzygyprobedepth": _tbProbeDepth = Math.Clamp(value, 1, 100); return true;
            case "syzygyroot": _tbRoot = value != 0; return true;
            case "syzygyprobelimit": _tbProbeLimit = Math.Clamp(value, 0, 7); return true;
            case "corrweight": _corrWeight = Math.Clamp(value, 0, 300); return true;
            case "softtime": _softTime = Math.Clamp(value, 10, 100); return true;
            case "caphist": T.CapHist = value; return true;
            case "conthist": T.ContHist = value; return true;
            case "lmrcut": T.LmrCut = value; return true;
            case "lmrcap": T.LmrCap = value; return true;
            case "seequiet": T.SeeQuiet = value; return true;
            case "seecap": T.SeeCap = value; return true;
            case "histprune": T.HistPrune = value; return true;
            case "futlmr": T.FutLmr = value; return true;
            case "qsfut": T.QsFut = value; return true;
            case "qscorr": T.QsCorr = value; return true;
            case "probcut": T.ProbCut = value; return true;
            case "nulldeep": T.NullDeep = value; return true;
            case "matscale": T.MatScale = value; return true;
            case "evalscale": T.EvalScale = value; return true;
            case "rfpsoft": T.RfpSoft = value; return true;
            case "ttfail": T.TtFail = value; return true;
            case "checkext": T.CheckExt = value; return true;
            case "histbonus": T.HistBonus = value; return true;
            case "prunepawns": T.PrunePawns = value; return true;
            case "threat": T.Threat = value; return true;
            case "chkord": T.ChkOrd = value; return true;
            case "tthist": T.TtHist = value; return true;
            case "pcsee": T.PcSee = value; return true;
            case "lmpdepth": T.LmpDepth = value; return true;
            case "evalhist": T.EvalHist = value; return true;
            case "qsevas": T.QsEvas = value; return true;
            case "qssoft": T.QsSoft = value; return true;
            case "tteval": T.TtEval = value; return true;
            case "improving": T.Improving = value; return true;
            case "fifty": T.Fifty = value; return true;
            case "razor": T.Razor = value; return true;
            case "deeper": T.Deeper = value; return true;
            case "cutcnt": T.CutCnt = value; return true;
            case "ttcap": T.TtCap = value; return true;
            case "prior": T.Prior = value; return true;
            case "nmpcut": T.NmpCut = value; return true;
            case "nodetm": T.NodeTm = value; return true;
            case "contcorr": T.ContCorr = value; return true;
            case "lmrall": T.LmrAll = value; return true;
            case "corrnp": T.CorrNp = value; return true;
            case "iircut": T.IirCut = value; return true;
            case "singext": T.SingExt = value; return true;
            case "contlmr": T.ContLmr = value; return true;
            case "rfpdepth": T.RfpDepth = value; return true;
            case "aspdelta": T.AspDelta = Math.Clamp(value, 5, 200); return true;
            default: return false;
        }
    }

    public volatile bool Stop;

    /// <summary>
    /// Cert mentre la cerca és de "go ponder": pensa sense límit de temps sobre la jugada prevista de l'rival.
    /// Es posa a fals amb <see cref="PonderHit"/> (o amb Stop, que talla la cerca).
    /// </summary>
    public volatile bool Pondering;

    /// <summary>S'activa quan Think ha inicialitzat el rellotge i els límits (necessari perquè "ponderhit" no es perdi).</summary>
    public readonly ManualResetEventSlim Ready = new(false);

    /// <summary>
    /// "ponderhit": l'rival ha jugat la jugada prevista. La cerca en curs continua i passa a tenir temps:
    /// el límit dur i el temps òptim es compten des d'ara, però es retallen segons el que ja s'ha pensat
    /// a l'espera: sense això el motor gastava més rellotge que sense ponder i perdia per temps.
    /// </summary>
    public void PonderHit(long limitMs, long softMs)
    {
        Ready.Wait(1000); // la cerca ha d'haver començat (Think restableix el rellotge i els límits en arrencar)
        long b = _sw.ElapsedMilliseconds;
        if (softMs > 0)
        {
            // Límit dur: el temps pensat a l'espera es descompta, fins a un mínim d'un temps òptim.
            limitMs = Math.Min(limitMs, Math.Max(softMs, limitMs - b));
            // Temps òptim: es descompta la meitat del que s'ha pensat, amb un mínim d'una quarta part.
            softMs = Math.Max(1, Math.Max(softMs - b / 2, softMs / 4));
        }
        Volatile.Write(ref _ponderBase, b);
        Volatile.Write(ref _softMs, softMs > 0 ? b + softMs : 0);
        Volatile.Write(ref _limitMs, limitMs > 0 ? b + limitMs : 0);
        Pondering = false;
    }

    /// <summary>
    /// Jugada que s'espera de l'rival després de <paramref name="best"/>: la que la taula de transposició
    /// recorda per a la posició resultant (la nostra PV només guarda la primera jugada). 0 si no n'hi ha o no és legal.
    /// </summary>
    public int PonderMove(Position pos, int best)
    {
        if (best == 0) return 0;
        var p = pos.Clone();
        if (!p.MakeMove(best)) return 0;
        if (!_tt.Probe(p.Key, out int tm, out _, out _, out _, out _) || tm == 0) return 0;
        int full = MoveGen.PseudoLegal(p, tm);
        if (full == 0 || !p.MakeMove(full)) return 0;
        return full;
    }

    public int BestMove { get; private set; }

    /// <summary>Puntuació (cp, des del bàndol que juga) de l'última iteració completada.</summary>
    public int LastScore { get; private set; }

    /// <summary>Límit de nodes (0 = sense límit). No s'inicia una iteració nova passat el límit, i la cerca es talla a 8 vegades el límit.</summary>
    public long NodeLimit { get; set; }

    public void SetHash(int megabytes) => _tt.Resize(megabytes);
    public void SetThreads(int n) => _threads = Math.Clamp(n, 1, 256);
    public int Threads => _threads;

    /// <summary>Nodes totals de l'última cerca (per a bench).</summary>
    public long Nodes => TotalNodes();

    public void NewGame()
    {
        _tt.Clear();
        Array.Clear(_history);
        Array.Clear(_capHist);
        Array.Clear(_cont);
        Array.Clear(_corr);
        Array.Clear(_corrNp);
        Array.Clear(_corrCont);
        foreach (var h in _helpers) { Array.Clear(h._history); Array.Clear(h._capHist); Array.Clear(h._cont); Array.Clear(h._corr); Array.Clear(h._corrNp); Array.Clear(h._corrCont); }
    }

    /// <summary>Nodes de tots els fils (per a la informació; el límit de nodes compta només el fil principal).</summary>
    long TotalNodes()
    {
        long n = Volatile.Read(ref _nodes);
        foreach (var h in _helpers) n += Volatile.Read(ref h._nodes);
        return n;
    }

    // History amb "gravity": el canvi es redueix a mesura que el valor s'acosta al màxim, així queda acotat.
    void BumpHistory(int m, int bonus)
    {
        ref int h = ref _history[(_pos.Side * 64 + MoveGen.From(m)) * 64 + MoveGen.To(m)];
        h += bonus - h * Math.Abs(bonus) / HistoryMax;
    }

    void UpdateQuietHistory(int m, int ply, int depth, ReadOnlySpan<int> tried)
    {
        if (ply < 128 && _killers[ply * 2 + 0] != m)
        {
            _killers[ply * 2 + 1] = _killers[ply * 2 + 0];
            _killers[ply * 2 + 0] = m;
        }
        // Bonus per a la jugada que talla i malus per a les tranquil·les provades abans que no han tallat.
        int bonus = Bonus(depth);
        BumpHistory(m, bonus);
        foreach (int q in tried) BumpHistory(q, -bonus);
        if (T.ContHist == 0) return;
        for (int back = 1; back <= 2; back++)
        {
            int c = ply >= back ? _line[ply - back] : -1;
            if (c < 0) continue;
            var row = _cont.AsSpan(c * 768, 768);
            BumpCont(row, m, bonus);
            foreach (int q in tried) BumpCont(row, q, -bonus);
        }
    }

    int Bonus(int depth) => T.HistBonus > 0 ? Math.Min(T.HistBonus * depth - T.HistBonus / 2, 1500) : Math.Min(depth * depth, 1500);

    int PieceTo(int m) => _pos.Board[MoveGen.From(m)] * 64 + MoveGen.To(m);

    void BumpCont(Span<short> row, int m, int bonus)
    {
        ref short h = ref row[PieceTo(m)];
        h = (short)(h + bonus - h * Math.Abs(bonus) / HistoryMax);
    }

    // Suma de les dues files de continuació per a la jugada (0 si no n'hi ha): entre -12000 i 12000.
    int ContScore(int m, int ply)
    {
        int pt = PieceTo(m), sum = 0;
        if (ply >= 1 && _line[ply - 1] >= 0) sum += _cont[_line[ply - 1] * 768 + pt];
        if (ply >= 2 && _line[ply - 2] >= 0) sum += _cont[_line[ply - 2] * 768 + pt];
        return sum;
    }

    // Índex a la taula de history de captures, o -1 si la jugada no captura res.
    int CaptureIndex(int m)
    {
        int to = MoveGen.To(m);
        int victim = MoveGen.Flag(m) == MoveGen.FlagEp ? Pc.Pawn : (_pos.Board[to] == -1 ? -1 : _pos.Board[to] % 6);
        return victim < 0 ? -1 : (_pos.Board[MoveGen.From(m)] * 64 + to) * 6 + victim;
    }

    void BumpCapture(int idx, int bonus)
    {
        ref int h = ref _capHist[idx];
        h += bonus - h * Math.Abs(bonus) / HistoryMax;
    }

    bool IsQuiet(int m) =>
        MoveGen.Promo(m) == 0 && MoveGen.Flag(m) != MoveGen.FlagEp && _pos.Board[MoveGen.To(m)] == -1;

    public int Think(Position pos, int maxDepth, long timeMs, Action<string>? info, long softMs = 0)
    {
        _ponderBase = 0;
        _limitMs = timeMs;
        _softMs = softMs;
        _sw.Restart();
        Ready.Set();
        _halt = false;
        _tt.NewSearch();

        // Moviment de reserva: el primer legal.
        BestMove = 0;
        LastScore = 0;
        Span<int> rootMoves = stackalloc int[320];
        int count = MoveGen.Generate(pos, rootMoves);
        for (int i = 0; i < count; i++)
        {
            if (!pos.MakeMove(rootMoves[i])) continue;
            pos.UnmakeMove();
            BestMove = rootMoves[i];
            break;
        }
        if (BestMove == 0) return 0;

        // Taules Syzygy a l'arrel: només es cerquen les jugades que conserven el millor resultat (DTZ).
        _rootAllowed = null;
        if (Syzygy.Enabled && _tbRoot)
        {
            var keep = Syzygy.RootMoves(pos, _tbProbeLimit);
            if (keep != null && keep.Length > 0)
            {
                _rootAllowed = keep;
                if (keep.Length == 1)
                {
                    BestMove = keep[0];
                    info?.Invoke($"info string Syzygy: jugada unica {MoveGen.ToUci(BestMove)}");
                    return BestMove;
                }
            }
        }

        // Fils ajudants (reutilitzats entre cerques perquè conservin la history).
        while (_helpers.Count < _threads - 1) _helpers.Add(new Searcher(_tt, _helpers.Count + 1, this));
        var threads = new List<Thread>();
        for (int i = 0; i < _threads - 1; i++)
        {
            var h = _helpers[i];
            var hp = pos.Clone();
            var th = new Thread(() => h.Iterate(hp, maxDepth, null), 16 * 1024 * 1024);
            th.Start();
            threads.Add(th);
        }

        Iterate(pos, maxDepth, info);

        _halt = true;
        foreach (var th in threads) th.Join();
        _halt = false;
        return BestMove;
    }

    /// <summary>Aprofundiment iteratiu d'un fil. El principal (id 0) informa i fixa BestMove; els ajudants només omplen la taula.</summary>
    void Iterate(Position pos, int maxDepth, Action<string>? info)
    {
        _pos = pos;
        _nodes = 0;
        _stopped = false;
        Array.Clear(_killers);
        Array.Clear(_rootNodes);
        // La history es conserva entre jugades però s'envelleix perquè no domini la cerca nova.
        for (int i = 0; i < _history.Length; i++) _history[i] /= 2;
        if (T.ContHist != 0 && _cont.Length == 0) _cont = new short[768 * 768];

        int stable = 0, prevBest = 0, prevScore = 0;
        for (int depth = 1; depth <= maxDepth; depth++)
        {
            // Els ajudants se salten alguns nivells perquè no repeteixin tots la mateixa feina.
            if (_id > 0 && depth > 1 && (depth + _id) % 3 == 0) continue;

            // Finestres d'aspiració: a partir de depth 5 es cerca al voltant de l'última puntuació
            // i s'eixampla (x2) cada cop que falla.
            int score;
            if (depth < 5 || _id > 0)
                score = Negamax(depth, -Inf, Inf, 0);
            else
            {
                int delta = T.AspDelta, a = Math.Max(-Inf, LastScore - delta), b = Math.Min(Inf, LastScore + delta);
                while (true)
                {
                    score = Negamax(depth, a, b, 0);
                    if (_stopped) break;
                    if (score <= a && a > -Inf) { a = Math.Max(-Inf, a - delta); delta *= 2; }
                    else if (score >= b && b < Inf) { b = Math.Min(Inf, b + delta); delta *= 2; }
                    else break;
                    if (delta > 600) { a = -Inf; b = Inf; }
                }
            }
            if (_stopped) break;
            if (_id > 0)
            {
                if (Math.Abs(score) > Mate - 100) break;
                continue;
            }

            BestMove = _rootBest;
            LastScore = score;
            long ms = _sw.ElapsedMilliseconds;
            long total = TotalNodes();
            long nps = ms > 0 ? total * 1000 / ms : total;
            info?.Invoke($"info depth {depth} score {FormatScore(score)} nodes {total} time {ms} nps {nps} pv {MoveGen.ToUci(BestMove)}");

            if (Math.Abs(score) > Mate - 100) break;
            if (NodeLimit > 0 && _nodes >= NodeLimit) break;
            // Temps tou: una iteració nova costa uns 2-3 cops l'anterior, així que si ja s'ha gastat
            // més de la fracció SoftTime del límit no s'arriba a acabar i només es malgasta el temps.
            // (Quan es pensa a l'espera de l'rival, el límit és 0 i això no s'aplica; després de "ponderhit" el rellotge
            // compta des de _ponderBase. S'ha de llegir _limitMs abans que _ponderBase: PonderHit els escriu a l'inrevés.)
            long lim = Volatile.Read(ref _limitMs), pb = Volatile.Read(ref _ponderBase);
            if (lim > 0 && (ms - pb) * 100 >= (lim - pb) * _softTime) break;

            // Temps òptim: si la millor jugada es manté, s'acaba abans; si canvia o la puntuació
            // cau respecte de la iteració anterior, es pensa més (sempre dins del límit dur).
            // L'estabilitat es compta sempre, també mentre es pensa a l'espera de l'rival.
            stable = depth > 1 && BestMove == prevBest ? stable + 1 : 0;
            double scale = StabilityScale[Math.Min(stable, StabilityScale.Length - 1)];
            if (depth > 1 && score < prevScore) scale *= 1.0 + Math.Min(prevScore - score, 100) / 200.0;
            // Temps segons l'esforç: si gairebé tots els nodes són per a la millor jugada, no hi ha dubte i s'acaba abans.
            if (T.NodeTm > 0 && depth >= 8)
            {
                long all = 0;
                foreach (long x in _rootNodes) all += x;
                if (all > 0) scale *= (1.5 - (double)_rootNodes[MoveGen.From(BestMove) * 64 + MoveGen.To(BestMove)] / all) * T.NodeTm / 100;
            }
            prevBest = BestMove;
            prevScore = score;
            long soft = Volatile.Read(ref _softMs);
            pb = Volatile.Read(ref _ponderBase);
            if (soft > 0 && depth >= 4 && ms - pb >= (soft - pb) * scale) break;
        }
    }

    static string FormatScore(int score)
    {
        if (Math.Abs(score) > Mate - 100)
        {
            int moves = (Mate - Math.Abs(score) + 1) / 2;
            return $"mate {(score > 0 ? moves : -moves)}";
        }
        return $"cp {score}";
    }

    bool CheckStop()
    {
        if ((_nodes & 2047) == 0)
        {
            if (_id > 0) { if (_master.Stop || _master._halt) _stopped = true; }
            else if (Stop || (_limitMs > 0 && _sw.ElapsedMilliseconds >= _limitMs)
                     || (NodeLimit > 0 && _nodes >= NodeLimit * 8))
                _stopped = true;
        }
        return _stopped;
    }

    // SkipLocalsInit: les llistes de jugades (stackalloc) s'escriuen abans de llegir-les; no cal posar-les a zero a cada node.
    [System.Runtime.CompilerServices.SkipLocalsInit]
    int Negamax(int depth, int alpha, int beta, int ply, bool allowNull = true, bool cut = false)
    {
        if (CheckStop()) return 0;
        _nodes++;

        if (ply > 0 && (_pos.Halfmove >= 100 || _pos.IsRepetition(ply) || _pos.InsufficientMaterial())) return 0;

        // Taules de finals Syzygy: just després d'una captura o d'un moviment de peó (Halfmove 0), amb poques peces.
        if (ply > 0 && _pos.Halfmove == 0 && Syzygy.Enabled && depth >= _tbProbeDepth && _pos.Castling == 0
            && System.Numerics.BitOperations.PopCount(_pos.Occ) <= Math.Min(Syzygy.MaxCardinality, _tbProbeLimit)
            && Syzygy.ProbeWdl(_pos, out Wdl tbWdl))
        {
            // Només la victòria i la derrota netes valen més que unes taules; les "maleïdes" són taules per la regla dels 50.
            return tbWdl == Wdl.Win ? TbWin - ply : tbWdl == Wdl.Loss ? -TbWin + ply : 0;
        }

        bool inCheck = _pos.InCheck();
        if (inCheck)
        {
            if (T.CheckExt != 0) { if (ply < 60) depth++; }
            else if (depth <= 0) depth = 1; // sense extensió, l'escac de l'horitzó es resol amb totes les fugides
        }
        if (depth <= 0) return Quiesce(alpha, beta, ply);
        if (ply >= MaxPly) return inCheck ? 0 : Eval.Evaluate(_pos);

        ulong key = _pos.Key;
        int alpha0 = alpha;
        int ttMove = 0;
        int ttEval = TranspositionTable.NoEval;
        int excl = _excl[ply];
        bool ttHit = false;
        int ttScore = 0, ttDepth = 0;
        Bound ttBound = Bound.Upper;
        if (_tt.Probe(key, out int tm, out int ts, out ttEval, out int td, out Bound tb))
        {
            ttMove = tm;
            // Les puntuacions de mat es guarden relatives a la posició, no a l'arrel.
            if (ts > Mate - 100) ts -= ply;
            else if (ts < -Mate + 100) ts += ply;
            ttHit = true; ttScore = ts; ttDepth = td; ttBound = tb;
            if (ply > 0 && td >= depth && excl == 0)
            {
                if (T.TtHist != 0 && ts >= beta && tb != Bound.Upper && tm != 0 && IsQuiet(tm)) BumpHistory(tm, Bonus(depth));
                if (tb == Bound.Exact) return ts;
                if (tb == Bound.Lower && ts >= beta) return ts;
                if (tb == Bound.Upper && ts <= alpha) return ts;
            }
        }

        // Reducció iterativa interna: sense jugada de la taula la posició no s'ha explorat mai a fons,
        // i l'ordenació serà dolenta; es cerca un nivell menys (la propera iteració ja trobarà la jugada).
        bool pv = beta - alpha > 1;
        if (depth >= _iirDepth && ttMove == 0 && (T.IirCut == 0 || pv || cut)) depth--;
        int rawEval = inCheck ? -Inf : ttEval != TranspositionTable.NoEval ? ttEval : Eval.Evaluate(_pos);
        int corrIdx = CorrIndex();
        int staticEval = rawEval;
        if (!inCheck) staticEval = Adjust(rawEval);
        if (!inCheck && _corrWeight > 0)
            staticEval = Math.Clamp(staticEval + Correction(corrIdx), -Mate + 100, Mate - 100);
        int contIdx = T.ContCorr > 0 && ply >= 2 && _line[ply - 1] >= 0 && _line[ply - 2] >= 0 ? _line[ply - 2] * 768 + _line[ply - 1] : -1;
        if (!inCheck && contIdx >= 0)
            staticEval = Math.Clamp(staticEval + _corrCont[contIdx] * T.ContCorr / (100 * CorrGrain), -Mate + 100, Mate - 100);
        _evals[ply] = inCheck ? -Inf : staticEval;
        _cutCnt[ply + 2] = 0;
        // L'avaluació millora si és més alta que la del mateix bàndol dos plies enrere (o quatre, si aleshores hi havia escac).
        int prevEval = ply >= 2 && _evals[ply - 2] != -Inf ? _evals[ply - 2] : ply >= 4 ? _evals[ply - 4] : -Inf;
        bool improving = !inCheck && staticEval > prevEval;
        // La jugada tranquil·la del rival que li ha millorat l'avaluació puja al history; la que l'hi ha empitjorat, baixa.
        if (T.EvalHist != 0 && !inCheck && excl == 0 && ply >= 1 && _lineHist[ply - 1] >= 0 && _evals[ply - 1] != -Inf)
        {
            int gain = Math.Clamp(-2 * (_evals[ply - 1] + staticEval), -300, 300);
            ref int gh = ref _history[_lineHist[ply - 1]];
            gh += gain - gh * Math.Abs(gain) / HistoryMax;
        }
        // Avaluació per a les podes del node: si la taula en sap una cota millor, es fa servir la seva puntuació.
        int eval = staticEval;
        if (T.TtEval != 0 && ttHit && !inCheck && Math.Abs(ttScore) < Mate - 1000
            && (ttBound == Bound.Exact || ttBound == (ttScore > staticEval ? Bound.Lower : Bound.Upper)))
            eval = ttScore;

        // Reverse futility: si l'avaluació estàtica supera beta amb un bon marge a poca profunditat,
        // la posició és tan bona que es talla sense cercar. No en PV, escac ni quan busquem mats.
        if (!pv && !inCheck && ply > 0 && depth <= T.RfpDepth && beta < Mate - 100 && beta > -Mate + 100
            && eval - _rfpMargin * (T.Improving != 0 && improving ? depth - 1 : depth) >= beta)
            return T.RfpSoft != 0 ? (eval + beta) / 2 : eval;

        // Razoring: si l'avaluació és molt per sota d'alfa a poca profunditat, només una captura la pot salvar.
        if (T.Razor > 0 && !pv && !inCheck && ply > 0 && excl == 0 && depth <= 4 && Math.Abs(alpha) < Mate - 1000
            && eval + T.Razor * (1 + depth * depth) <= alpha)
        {
            int rs = Quiesce(alpha, beta, ply);
            if (_stopped) return 0;
            if (rs <= alpha) return rs;
        }

        // Null move: si passant el torn la posició encara supera beta, és molt probable que
        // qualsevol jugada real també ho faci, i es poda. No en escac, ni sense peces
        // (zugzwang), ni dues vegades seguides, ni quan busquem mats.
        if (allowNull && !inCheck && ply > 0 && depth >= 3 && beta < Mate - 100
            && _pos.HasNonPawnMaterial(_pos.Side) && eval >= beta && (T.NmpCut == 0 || cut))
        {
            int r = T.NullDeep != 0 ? 2 + T.NullDeep + depth / 3 + Math.Min((eval - beta) / 200, 3) : 2 + depth / 6;
            _line[ply] = -1;
            _lineHist[ply] = -1;
            _pos.MakeNullMove();
            _tt.Prefetch(_pos.Key);
            int ns = -Negamax(depth - 1 - r, -beta, -beta + 1, ply + 1, false);
            _pos.UnmakeNullMove();
            if (_stopped) return 0;
            if (ns >= beta) return ns >= TbWin - 1000 ? beta : ns; // ni mats ni victòries per taules sense demostrar
        }

        // ProbCut: si una captura ja supera beta amb un marge ampli en una cerca molt reduïda, la cerca
        // completa gairebé segur que també superarà beta, i es poda.
        int pcBeta = beta + T.ProbCut;
        if (T.ProbCut > 0 && !pv && !inCheck && ply > 0 && excl == 0 && depth >= 5 && Math.Abs(beta) < Mate - 1000
            && !(ttHit && ttDepth >= depth - 3 && ttScore < pcBeta))
        {
            int ps = ProbCutSearch(depth, pcBeta, ply, ttMove, cut, T.PcSee != 0 ? (pcBeta - staticEval) / 2 : 0, out int pm);
            if (_stopped) return 0;
            if (pm != 0)
            {
                _tt.Store(key, pm, ps, Math.Clamp(rawEval, -Mate, Mate), depth - 3, Bound.Lower);
                return ps;
            }
        }

        // La jugada de la taula es prova abans de generar les altres: si talla (el cas més freqüent), el node
        // s'estalvia generar i puntuar totes les jugades. L'ordre de la resta és el mateix que abans.
        Span<int> moves = stackalloc int[320];
        Span<int> scores = stackalloc int[320];
        int n = 0;
        bool generated = false;
        int ttFull = ttMove != 0 ? MoveGen.PseudoLegal(_pos, ttMove) : 0;

        bool ttCap = ttFull != 0 && !IsQuiet(ttFull);

        int legal = 0, best = -Inf, bestMove = 0, triedCount = 0;
        Span<int> tried = stackalloc int[64];
        Span<int> triedCap = stackalloc int[32]; // índexs de history de les captures provades sense tall
        int capCount = 0;
        for (int i = 0; ; i++)
        {
            int m;
            if (i == 0 && ttFull != 0) m = ttFull;
            else
            {
                if (!generated)
                {
                    generated = true;
                    n = MoveGen.Generate(_pos, moves);
                    ScoreMoves(moves, scores, n, ttMove, ply);
                    if (ttFull != 0) PickBest(moves, scores, 0, n); // la de la taula (ja provada) queda a la posició 0
                }
                if (i >= n) break;
                PickBest(moves, scores, i, n);
                m = moves[i];
                // Les captures que perden material van darrere de totes les tranquil·les. El SEE es mira quan toca provar
                // la captura, no abans: els nodes que tallen aviat s'estalvien el de totes les altres.
                while (scores[i] > 8500 && scores[i] < 1_000_000 && See.Loses(_pos, m))
                {
                    scores[i] -= 40000;
                    PickBest(moves, scores, i, n);
                    m = moves[i];
                }
            }
            if (m == excl) continue;
            if (ply == 0 && _master._rootAllowed != null && Array.IndexOf(_master._rootAllowed, m) < 0) continue;
            bool quiet = IsQuiet(m); // abans de fer la jugada
            int capIdx = T.CapHist != 0 ? CaptureIndex(m) : -1;
            // Captura que perd material (ScoreMoves la posa al final de tot, per sota de -20000).
            bool losing = generated && !quiet && scores[i] < -20000;
            int cont = quiet && T.ContHist != 0 && (T.HistPrune > 0 || T.ContLmr != 0) ? ContScore(m, ply) : 0;
            int hist = _history[(_pos.Side * 64 + MoveGen.From(m)) * 64 + MoveGen.To(m)];
            // Extensió singular: si la jugada de la taula és molt millor que totes les altres (la cerca a
            // profunditat reduïda sense ella queda per sota d'un llindar), s'allarga un nivell. Si fins i tot
            // sense ella es supera beta, la posició es poda (multi-cut).
            int ext = 0;
            if (ply > 0 && excl == 0 && m == ttMove && ttHit && depth >= _singDepth && ttDepth >= depth - 3
                && ttBound != Bound.Upper && Math.Abs(ttScore) < Mate - 100)
            {
                int sBeta = ttScore - depth * _singMargin / 16;
                _excl[ply] = m;
                int ss = Negamax((depth - 1) / 2, sBeta - 1, sBeta, ply, false, cut);
                _excl[ply] = 0;
                if (_stopped) return 0;
                if (ss < sBeta) ext = T.SingExt != 0 && !pv && ss < sBeta - 25 && ply < 60 ? 2 : 1;
                else if (sBeta >= beta) return sBeta;
                else if (T.SingExt != 0 && ttScore >= beta) ext = -2;
                else if (T.SingExt != 0 && cut) ext = -1;
            }

            // Futility: a poca profunditat, una jugada tranquil·la que no dona escac i amb l'avaluació
            // molt per sota d'alfa no la remuntarà. Sempre es cerca la primera jugada legal.
            // La legalitat i l'escac es miren sense fer la jugada (excepte l'enroc), que és molt més barat.
            bool futile = quiet && legal >= 1 && !pv && !inCheck && depth <= 4 && alpha > -Mate + 100
                          && staticEval + _futMargin * depth <= alpha;
            // Poda de jugades tardanes (LMP): a poca profunditat, les tranquil·les del final de la llista
            // gairebé mai no són la millor. Es tracten com les fútils (les que donen escac es cerquen igual).
            futile |= quiet && !pv && !inCheck && ply > 0 && depth <= T.LmpDepth && best > -TbWin + 1000
                      && legal >= 3 + depth * depth;
            // Podes amb la profunditat que quedaria després de reduir (com més tard ve la jugada, més petita). Mai si la millor
            // fins ara és una derrota segura (mat o taules de finals): potser la jugada podada era la que salvava.
            if (!futile && ply > 0 && legal >= 1 && !pv && !inCheck && best > -TbWin + 1000 && alpha > -Mate + 1000
                && (T.PrunePawns != 0 || _pos.HasNonPawnMaterial(_pos.Side)))
            {
                if (quiet)
                {
                    int lmrDepth = Math.Max(0, depth - 1 - Math.Max(0, _lmr[Math.Min(depth, 63) * 64 + Math.Min(legal + 1, 63)] - hist / _lmrHist));
                    if (T.HistPrune > 0 && lmrDepth <= 5)
                        futile = hist + cont < -T.HistPrune * depth;
                    if (T.FutLmr > 0 && lmrDepth <= 8)
                        futile |= staticEval + 60 + _futMargin * lmrDepth <= alpha;
                    if (T.SeeQuiet > 0 && !futile && lmrDepth <= 8 && MoveGen.Flag(m) != MoveGen.FlagCastle)
                        futile = See.Evaluate(_pos, m) < -T.SeeQuiet * lmrDepth * lmrDepth;
                }
                else if (T.SeeCap > 0 && losing && MoveGen.Promo(m) == 0 && See.Evaluate(_pos, m) < -T.SeeCap * depth) continue;
            }
            if (futile && MoveGen.Flag(m) != MoveGen.FlagCastle)
            {
                if (!_pos.QuietLegal(m)) continue;
                if (!_pos.QuietGivesCheck(m)) { legal++; continue; }
                futile = false; // dona escac: no es poda
            }

            long nodes0 = _nodes;
            _line[ply] = PieceTo(m);
            _lineHist[ply] = quiet ? (_pos.Side * 64 + MoveGen.From(m)) * 64 + MoveGen.To(m) : -1;
            if (!_pos.MakeMove(m)) continue;
            _tt.Prefetch(_pos.Key);
            legal++;

            if (futile && !_pos.InCheck())
            {
                _pos.UnmakeMove();
                continue;
            }

            // PVS: la primera jugada es cerca amb finestra completa; la resta amb finestra nul·la
            // (amb LMR si cal) i només es repeteixen amb finestra completa si superen alfa en un node PV.
            int score;
            if (legal == 1) score = -Negamax(depth - 1 + ext, -beta, -alpha, ply + 1, true, !pv && !cut);
            else
            {
                bool special = quiet && (inCheck || m == _killers[ply * 2 + 0] || m == _killers[ply * 2 + 1] || _pos.InCheck());
                bool reduce = quiet && depth >= 3 && legal >= _lmrStart && ply > 0 && (T.LmrAll != 0 || !special);
                int r = 0;
                if (reduce)
                {
                    // Les jugades amb bon history (que han tallat sovint) es redueixen menys.
                    int h = T.ContLmr != 0 ? (hist + cont) / 2 : hist;
                    r = _lmr[Math.Min(depth, 63) * 64 + Math.Min(legal, 63)] - h / _lmrHist;
                    if (cut) r += T.LmrCut;
                    if (special) r--;
                    if (T.Improving != 0 && !improving) r++;
                    if (T.TtCap != 0 && ttCap) r++;
                    if (T.CutCnt != 0 && _cutCnt[ply + 1] > 2) r++;
                    r = Math.Min(r, depth - 2);
                }
                else if (T.LmrCap != 0 && !quiet && depth >= 3 && legal >= _lmrStart && ply > 0 && !inCheck && !_pos.InCheck())
                {
                    // Captures tardanes: les que perden material es redueixen com les tranquil·les; les altres, dos nivells menys.
                    r = _lmr[Math.Min(depth, 63) * 64 + Math.Min(legal, 63)] - (losing ? 0 : 2);
                    if (cut) r += T.LmrCut;
                    r = Math.Min(r, depth - 2);
                }
                score = r > 0 ? -Negamax(depth - 1 + ext - r, -alpha - 1, -alpha, ply + 1, true, true) : alpha + 1;
                int nd = depth - 1 + ext;
                if (T.Deeper != 0 && r > 0 && score > alpha)
                {
                    // La cerca reduïda ha superat alfa: si ho fa de molt, es mira un nivell més; si és just, un de menys.
                    if (score > best + 40 + 2 * nd && ply < 60) nd++;
                    else if (score < best + 8) nd--;
                }
                if (score > alpha) score = -Negamax(nd, -alpha - 1, -alpha, ply + 1, true, !cut);
                if (pv && score > alpha && score < beta) score = -Negamax(depth - 1 + ext, -beta, -alpha, ply + 1);
            }
            _pos.UnmakeMove();
            if (_stopped) return 0;
            if (ply == 0) _rootNodes[MoveGen.From(m) * 64 + MoveGen.To(m)] += _nodes - nodes0;

            if (score > best)
            {
                best = score;
                bestMove = m;
                if (ply == 0) _rootBest = m;
                if (score > alpha)
                {
                    alpha = score;
                    if (alpha >= beta)
                    {
                        _cutCnt[ply]++;
                        if (quiet) UpdateQuietHistory(m, ply, depth, tried[..triedCount]);
                        int capBonus = Bonus(depth);
                        if (capIdx >= 0) BumpCapture(capIdx, capBonus);
                        foreach (int c in triedCap[..capCount]) BumpCapture(c, -capBonus);
                        break;
                    }
                }
            }
            if (quiet && triedCount < tried.Length) tried[triedCount++] = m;
            if (capIdx >= 0 && capCount < triedCap.Length) triedCap[capCount++] = capIdx;
        }

        if (legal == 0) return excl != 0 ? alpha0 : inCheck ? -Mate + ply : 0;

        // Si cap jugada no supera alfa, la "millor" és arbitrària: es conserva la que ja hi havia a la taula.
        if (T.TtFail != 0 && best <= alpha0) bestMove = 0;
        // Cap jugada no supera alfa: la tranquil·la que ha portat el rival fins aquí era bona, i es recorda.
        if (T.Prior != 0 && best <= alpha0 && excl == 0 && ply >= 1 && _lineHist[ply - 1] >= 0)
        {
            int pb = Bonus(depth);
            ref int ph = ref _history[_lineHist[ply - 1]];
            ph += pb - ph * pb / HistoryMax;
            for (int back = 2; back <= 3 && T.ContHist != 0; back++)
                if (ply >= back && _line[ply - back] >= 0)
                {
                    ref short pc = ref _cont[_line[ply - back] * 768 + _line[ply - 1]];
                    pc = (short)(pc + pb - pc * pb / HistoryMax);
                }
        }
        int stored = best;
        if (stored > Mate - 100) stored += ply;
        else if (stored < -Mate + 100) stored -= ply;
        Bound bound = best >= beta ? Bound.Lower : best > alpha0 ? Bound.Exact : Bound.Upper;

        // Aprèn la correcció: només si el resultat no és un mat, la millor jugada no és una captura i la
        // cota és coherent amb el signe de l'error (una cota inferior per sota de l'avaluació no diu res).
        if (excl == 0 && !inCheck && Math.Abs(best) < Mate - 100 && (bestMove == 0 || IsQuiet(bestMove))
            && !(bound == Bound.Lower && best <= staticEval) && !(bound == Bound.Upper && best >= staticEval))
        {
            int target = Math.Clamp(best - rawEval, -CorrLimit, CorrLimit) * CorrGrain;
            ref int e = ref _corr[_pos.Side * CorrSize + corrIdx];
            e += (target - e) * Math.Min(depth + 1, 16) / 256;
            if (contIdx >= 0)
            {
                ref int ec = ref _corrCont[contIdx];
                ec += (target - ec) * Math.Min(depth + 1, 16) / 256;
            }
            if (T.CorrNp > 0)
                for (int c = 0; c < 2; c++)
                {
                    ref int en = ref _corrNp[(c * 2 + _pos.Side) * CorrSize + PieceIndex(c)];
                    en += (target - en) * Math.Min(depth + 1, 16) / 256;
                }
        }

        if (excl == 0) _tt.Store(key, bestMove == 0 && T.TtFail != 0 ? ttMove : bestMove, stored, inCheck ? TranspositionTable.NoEval : Math.Clamp(rawEval, -Mate, Mate), depth, bound);
        return best;
    }

    // Prova les captures que no perden material amb la quiescència i, si aguanten, amb una cerca reduïda contra pcBeta.
    // move = 0 si cap no la supera.
    int ProbCutSearch(int depth, int pcBeta, int ply, int ttMove, bool cut, int minSee, out int move)
    {
        move = 0;
        Span<int> moves = stackalloc int[320];
        Span<int> scores = stackalloc int[320];
        int n = MoveGen.Generate(_pos, moves, capturesOnly: true);
        ScoreMoves(moves, scores, n, ttMove, ply);
        for (int i = 0; i < n; i++)
        {
            PickBest(moves, scores, i, n);
            int m = moves[i];
            if (IsQuiet(m) || See.Loses(_pos, m)) continue;
            if (minSee > 0 && MoveGen.Promo(m) == 0 && See.Evaluate(_pos, m) < minSee) continue; // el SEE compta el peó com a 100
            _line[ply] = PieceTo(m);
            _lineHist[ply] = -1;
            if (!_pos.MakeMove(m)) continue;
            _tt.Prefetch(_pos.Key);
            int score = -Quiesce(-pcBeta, -pcBeta + 1, ply + 1);
            if (score >= pcBeta) score = -Negamax(depth - 4, -pcBeta, -pcBeta + 1, ply + 1, true, !cut);
            _pos.UnmakeMove();
            if (_stopped) return 0;
            if (score >= pcBeta) { move = m; return score; }
        }
        return 0;
    }

    // Ajusta l'avaluació de la xarxa segons el material que queda i les jugades sense progrés.
    int Adjust(int eval)
    {
        if (T.EvalScale != 100) eval = eval * T.EvalScale / 100;
        if (T.MatScale != 0)
        {
            ulong Of(int t) => _pos.Bb[t] | _pos.Bb[6 + t];
            int phase = 3 * System.Numerics.BitOperations.PopCount(Of(Pc.Knight) | Of(Pc.Bishop))
                        + 5 * System.Numerics.BitOperations.PopCount(Of(Pc.Rook)) + 9 * System.Numerics.BitOperations.PopCount(Of(Pc.Queen));
            eval = eval * (6200 + T.MatScale * (phase - 40)) / 6200; // 62 = totes les peces; 40, un mig joc habitual
        }
        if (T.Fifty != 0) eval = eval * (200 - _pos.Halfmove) / 200;
        return eval;
    }

    // Correcció de l'avaluació estàtica, en centipeons.
    int Correction(int pawnIdx)
    {
        long c = (long)_corr[_pos.Side * CorrSize + pawnIdx] * _corrWeight;
        if (T.CorrNp > 0)
            c += (long)(_corrNp[_pos.Side * CorrSize + PieceIndex(0)] + _corrNp[(2 + _pos.Side) * CorrSize + PieceIndex(1)]) * T.CorrNp;
        return (int)(c / (100 * CorrGrain));
    }

    // Hash de les peces (sense els peons) d'un color.
    int PieceIndex(int color)
    {
        int b = color * 6;
        ulong h = _pos.Bb[b + Pc.Knight] * 0x9E3779B97F4A7C15UL ^ _pos.Bb[b + Pc.Bishop] * 0xC2B2AE3D27D4EB4FUL
                ^ _pos.Bb[b + Pc.Rook] * 0x165667B19E3779F9UL ^ _pos.Bb[b + Pc.Queen] * 0xD6E8FEB86659FD93UL
                ^ _pos.Bb[b + Pc.King] * 0xA0761D6478BD642FUL;
        h ^= h >> 32;
        h ^= h >> 15;
        return (int)(h & (CorrSize - 1));
    }

    // Índex de la taula de correcció: hash de les posicions dels peons de les dues bandes.
    int CorrIndex()
    {
        ulong h = _pos.Bb[Pc.Pawn] * 0x9E3779B97F4A7C15UL ^ _pos.Bb[6 + Pc.Pawn] * 0xC2B2AE3D27D4EB4FUL;
        h ^= h >> 29;
        return (int)(h & (CorrSize - 1));
    }

    [System.Runtime.CompilerServices.SkipLocalsInit]
    int Quiesce(int alpha, int beta, int ply)
    {
        if (CheckStop()) return 0;
        _nodes++;

        if (_pos.InsufficientMaterial()) return 0;

        // Taula de transposició: qualsevol entrada (de qualsevol profunditat) serveix per tallar fora de PV
        // i dona l'avaluació estàtica sense tornar-la a calcular.
        ulong key = _pos.Key;
        bool pv = beta - alpha > 1;
        int ttMove = 0, ttEval = TranspositionTable.NoEval;
        bool ttHit = false;
        if (_tt.Probe(key, out int tm, out int ts, out ttEval, out _, out Bound tb))
        {
            ttHit = true;
            ttMove = tm;
            if (ts > Mate - 100) ts -= ply;
            else if (ts < -Mate + 100) ts += ply;
            if (!pv)
            {
                if (tb == Bound.Exact) return ts;
                if (tb == Bound.Lower && ts >= beta) return ts;
                if (tb == Bound.Upper && ts <= alpha) return ts;
            }
        }

        // En escac no es pot "passar": en lloc de l'avaluació es miren totes les fugides.
        bool evas = T.QsEvas != 0 && ply < MaxPly && _pos.InCheck();
        int stand = evas ? -Mate + ply : ttEval != TranspositionTable.NoEval ? ttEval : Eval.Evaluate(_pos);
        int standStore = evas ? TranspositionTable.NoEval : Math.Clamp(stand, -Mate, Mate);
        if (!evas)
        {
            stand = Adjust(stand);
            if (T.QsCorr != 0) stand = Math.Clamp(stand + Correction(CorrIndex()), -Mate + 100, Mate - 100);
            if (T.TtEval != 0 && ttHit && Math.Abs(ts) < Mate - 1000 && (tb == Bound.Exact || tb == (ts > stand ? Bound.Lower : Bound.Upper))) stand = ts;
            if (stand >= beta)
            {
                int sb = T.QsSoft != 0 ? stand : beta;
                _tt.Store(key, 0, sb, standStore, 0, Bound.Lower);
                return sb;
            }
        }
        int alpha0 = alpha, best = stand, legal = 0;
        if (stand > alpha) alpha = stand;

        // Com a Negamax, la jugada de la taula primer i sense generar; aquí només si és una de les que
        // la quiescència genera (captura, captura al pas o promoció; en escac, qualsevol).
        Span<int> moves = stackalloc int[320];
        Span<int> scores = stackalloc int[320];
        int n = 0;
        bool generated = false;
        int ttFull = ttMove != 0 ? MoveGen.PseudoLegal(_pos, ttMove) : 0;
        if (!evas && ttFull != 0 && _pos.Board[MoveGen.To(ttFull)] == -1 && MoveGen.Flag(ttFull) != MoveGen.FlagEp && MoveGen.Promo(ttFull) == 0)
            ttFull = 0;

        int bestMove = 0;
        for (int i = 0; ; i++)
        {
            int m;
            if (i == 0 && ttFull != 0) m = ttFull;
            else
            {
                if (!generated)
                {
                    generated = true;
                    n = MoveGen.Generate(_pos, moves, capturesOnly: !evas);
                    ScoreMoves(moves, scores, n, ttMove);
                    if (ttFull != 0) PickBest(moves, scores, 0, n);
                }
                if (i >= n) break;
                PickBest(moves, scores, i, n);
                m = moves[i];
            }
            if (evas)
            {
                // Un cop hi ha una fugida que no perd per mat, les que deixen material no es miren.
                if (best > -Mate + 1000 && MoveGen.Flag(m) != MoveGen.FlagCastle && See.Evaluate(_pos, m) < 0) continue;
            }
            else
            {
                // Futility: ni guanyant la peça sencera (i un marge) s'arriba a alfa.
                if (T.QsFut > 0 && MoveGen.Promo(m) == 0 && alpha < Mate - 1000)
                {
                    int to = MoveGen.To(m);
                    int victim = _pos.Board[to] == -1 ? Pc.Pawn : _pos.Board[to] % 6;
                    int fut = stand + NetValue[victim] + T.QsFut;
                    if (fut <= alpha) { if (fut > best) best = fut; continue; }
                }
                if (See.Loses(_pos, m)) continue; // SEE: a la quiescència les captures perdedores no es miren
            }
            if (!_pos.MakeMove(m)) continue;
            _tt.Prefetch(_pos.Key);
            legal++;
            int score = -Quiesce(-beta, -alpha, ply + 1);
            _pos.UnmakeMove();
            if (_stopped) return 0;
            if (score > best) best = score;
            if (score >= beta)
            {
                int sb = T.QsSoft != 0 ? score : beta;
                _tt.Store(key, m, ToTable(sb, ply), standStore, 0, Bound.Lower);
                return sb;
            }
            if (score > alpha) { alpha = score; bestMove = m; }
        }
        if (evas && legal == 0) return -Mate + ply;
        int ret = T.QsSoft != 0 ? best : alpha;
        _tt.Store(key, bestMove, ToTable(ret, ply), standStore, 0, alpha > alpha0 ? Bound.Exact : Bound.Upper);
        return ret;
    }

    // Les puntuacions de mat es desen relatives a la posició, no a l'arrel.
    static int ToTable(int score, int ply) => score > Mate - 100 ? score + ply : score < -Mate + 100 ? score - ply : score;

    // Caselles que ataca el rival amb peons (0), amb peons i peces menors (1) i també amb torres (2).
    void ThreatMaps(out ulong byPawn, out ulong byMinor, out ulong byRook)
    {
        const ulong FileA = 0x0101010101010101UL, FileH = 0x8080808080808080UL;
        int them = _pos.Side ^ 1, b = them * 6;
        ulong occ = _pos.Occ, p = _pos.Bb[b + Pc.Pawn];
        byPawn = them == 0 ? ((p & ~FileA) << 7) | ((p & ~FileH) << 9) : ((p & ~FileH) >> 7) | ((p & ~FileA) >> 9);
        byMinor = byPawn;
        for (ulong q = _pos.Bb[b + Pc.Knight]; q != 0; q &= q - 1) byMinor |= Attacks.Knight[System.Numerics.BitOperations.TrailingZeroCount(q)];
        for (ulong q = _pos.Bb[b + Pc.Bishop]; q != 0; q &= q - 1) byMinor |= Attacks.Bishop(System.Numerics.BitOperations.TrailingZeroCount(q), occ);
        byRook = byMinor;
        for (ulong q = _pos.Bb[b + Pc.Rook]; q != 0; q &= q - 1) byRook |= Attacks.Rook(System.Numerics.BitOperations.TrailingZeroCount(q), occ);
    }

    void ScoreMoves(Span<int> moves, Span<int> scores, int n, int ttMove = 0, int ply = -1)
    {
        ulong byPawn = 0, byMinor = 0, byRook = 0, diagCheck = 0, lineCheck = 0;
        int enemyKing = 0;
        if (ply >= 0)
        {
            if (T.Threat != 0) ThreatMaps(out byPawn, out byMinor, out byRook);
            if (T.ChkOrd != 0)
            {
                enemyKing = _pos.KingSquare(_pos.Side ^ 1);
                diagCheck = Attacks.Bishop(enemyKing, _pos.Occ);
                lineCheck = Attacks.Rook(enemyKing, _pos.Occ);
            }
        }
        for (int i = 0; i < n; i++)
        {
            int m = moves[i];
            if (ttMove != 0 && (m & TranspositionTable.MoveMask) == ttMove) { scores[i] = 1_000_000; continue; }
            int from = MoveGen.From(m), to = MoveGen.To(m);
            int attacker = _pos.Board[from] % 6;
            int score = 0;
            int victim = MoveGen.Flag(m) == MoveGen.FlagEp ? Pc.Pawn : (_pos.Board[to] == -1 ? -1 : _pos.Board[to] % 6);
            if (victim >= 0)
            {
                score = 10000 + Eval.Value[victim] * 10 - attacker;
                if (T.CapHist != 0) score += _capHist[(_pos.Board[from] * 64 + to) * 6 + victim] / 8;
            }
            int promo = MoveGen.Promo(m);
            if (promo != 0) score += 9000 + Eval.Value[promo];
            else if (victim < 0 && ply >= 0 && ply < 128)
            {
                // Jugada tranquil·la: killers per sobre, després history (< 7000, sota de les captures).
                if (m == _killers[ply * 2 + 0]) score = 8000;
                else if (m == _killers[ply * 2 + 1]) score = 7500;
                else
                {
                    score = _history[(_pos.Side * 64 + from) * 64 + to];
                    if (T.ContHist != 0) score = (score + ContScore(m, ply)) / 3; // entre -6000 i 6000, com abans
                    if (T.Threat != 0 && attacker is >= Pc.Knight and <= Pc.Queen)
                    {
                        ulong danger = attacker == Pc.Queen ? byRook : attacker == Pc.Rook ? byMinor : byPawn;
                        int w = attacker == Pc.Queen ? T.Threat * 2 : attacker == Pc.Rook ? T.Threat * 3 / 2 : T.Threat;
                        if ((danger >> from & 1) != 0) score += w;
                        if ((danger >> to & 1) != 0) score -= w;
                    }
                    if (T.ChkOrd != 0)
                    {
                        ulong from2 = attacker switch
                        {
                            Pc.Pawn => Attacks.Pawn[(_pos.Side ^ 1) * 64 + enemyKing],
                            Pc.Knight => Attacks.Knight[enemyKing],
                            Pc.Bishop => diagCheck,
                            Pc.Rook => lineCheck,
                            Pc.Queen => diagCheck | lineCheck,
                            _ => 0UL,
                        };
                        if ((from2 >> to & 1) != 0 && MoveGen.Flag(m) != MoveGen.FlagCastle && See.Evaluate(_pos, m) >= 0) score += T.ChkOrd;
                    }
                    score = Math.Clamp(score, -15000, 7200); // per sota de les killers i per sobre de les captures que perden material
                }
            }
            scores[i] = score;
        }
    }

    static void PickBest(Span<int> moves, Span<int> scores, int start, int n)
    {
        int best = start;
        for (int j = start + 1; j < n; j++)
            if (scores[j] > scores[best]) best = j;
        if (best == start) return;
        (moves[start], moves[best]) = (moves[best], moves[start]);
        (scores[start], scores[best]) = (scores[best], scores[start]);
    }
}
