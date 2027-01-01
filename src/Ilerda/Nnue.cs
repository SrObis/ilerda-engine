using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Ilerda;

/// <summary>
/// Avaluació NNUE: xarxa 768 -> N (x2 perspectives) -> 1 amb SCReLU, entrenada amb bullet (format de
/// <c>quantised.bin</c>: pesos de la capa d'entrada [característica][neurona], biaixos, pesos de sortida
/// [propi N, rival N] i biaix de sortida, tot en i16 little-endian).
/// Les característiques són (peça, casella) vistes des de cada bàndol: les peces pròpies al bloc 0, les del
/// rival al 384, i la casella girada en vertical per a les negres. Com que no depenen del rei, els acumuladors
/// s'actualitzen sumant i restant una característica a cada peça afegida o treta.
/// </summary>
public static class Nnue
{
    const int Qa = 255, Qb = 64, Scale = 400;

    public static int Hidden { get; private set; }
    public static bool Loaded => Hidden != 0;

    /// <summary>Nombre de buckets de sortida (1 = xarxa sense buckets, 8 = per nombre de peces).</summary>
    public static int Buckets { get; private set; } = 1;

    /// <summary>Buckets d'entrada pel quadrat del propi rei (1 = sense; 10 = xarxa amb buckets de rei i mirall horitzontal).</summary>
    public static int InputBuckets { get; private set; } = 1;

    /// <summary>True si la xarxa gira el tauler (columna ^ 7) quan el propi rei és a les columnes e-h.</summary>
    public static bool Mirall { get; private set; }

    // Una xarxa d'una sola zona amb mirall té la mateixa mida que una de normal: el fitxer acaba amb aquesta marca (64 bytes).
    static readonly byte[] MarcaMirall = System.Text.Encoding.ASCII.GetBytes("ILERDA-MIRALL-1".PadRight(64));

    // Distribució de bullet (examples/progression/3_input_buckets.rs) per a les columnes a-d; les e-h es miren (columna ^ 7).
    static readonly int[] KingBucketLayout =
    {
        0, 1, 2, 3,
        4, 4, 5, 5,
        6, 6, 6, 6,
        7, 7, 7, 7,
        8, 8, 8, 8,
        8, 8, 8, 8,
        9, 9, 9, 9,
        9, 9, 9, 9,
    };
    static readonly int[] _kb = BuildKingBuckets();
    static int[] BuildKingBuckets()
    {
        var kb = new int[64];
        for (int i = 0; i < 64; i++) kb[i] = KingBucketLayout[(i / 8) * 4 + new[] { 0, 1, 2, 3, 3, 2, 1, 0 }[i % 8]];
        return kb;
    }

    static short[] _l0w = Array.Empty<short>(); // [768 * InputBuckets][Hidden]
    static short[] _l0b = Array.Empty<short>(); // [Hidden]
    static short[] _l1w = Array.Empty<short>(); // [Buckets][2 * Hidden]: bàndol que juga, després l'altre
    static short[] _l1b = Array.Empty<short>(); // [Buckets]
    static bool _fastOut; // tots els pesos de sortida caben al camí d'AVX2 (|w| ≤ 128)

    /// <summary>Carrega la xarxa. Retorna false si el fitxer no existeix o no té la mida d'una xarxa 768 -> N -> 1.</summary>
    public static bool Load(string path, out string error)
    {
        error = "";
        try
        {
            return Parse(File.ReadAllBytes(path), out error);
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    /// <summary>Carrega la xarxa que va dins de l'executable (recurs <c>Ilerda.net</c>).</summary>
    public static bool LoadEmbedded()
    {
        using var stream = typeof(Nnue).Assembly.GetManifestResourceStream("Ilerda.net");
        if (stream == null) return false;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Parse(ms.ToArray(), out _);
    }

    static bool Parse(byte[] raw, out string error)
    {
        error = "";
        try
        {
            // Mida = (768*I*N + N + B*2N + B) * 2 bytes, arrodonida a múltiple de 64, amb B = 1 (sense buckets) o 8
            // de sortida, i I = 1 (sense buckets d'entrada) o 10 (buckets de rei amb mirall).
            int h = 0, nb = 1, ib = 1;
            bool marca = raw.Length > 64 && raw.AsSpan(raw.Length - 64).SequenceEqual(MarcaMirall);
            if (marca) raw = raw[..^64];
            foreach (int i in new[] { 1, 10 })
            {
                foreach (int b in new[] { 1, 8 })
                {
                    for (int n = 16; n <= 4096 && h == 0; n += 16)
                    {
                        int bytes = (768 * i * n + n + b * 2 * n + b) * 2;
                        if ((bytes + 63) / 64 * 64 == raw.Length) { h = n; nb = b; ib = i; }
                    }
                    if (h != 0) break;
                }
                if (h != 0) break;
            }
            if (h == 0) { error = $"mida inesperada ({raw.Length} bytes)"; return false; }

            var s = new short[raw.Length / 2];
            Buffer.BlockCopy(raw, 0, s, 0, raw.Length);
            int w0 = 768 * ib * h;
            _l0w = s[..w0];
            _l0b = s[w0..(w0 + h)];
            _l1w = s[(w0 + h)..(w0 + (1 + 2 * nb) * h)];
            _l1b = s[(w0 + (1 + 2 * nb) * h)..(w0 + (1 + 2 * nb) * h + nb)];
            // El camí ràpid d'AVX2 multiplica activació (≤ 255) per pes en i16: només val si cap pes passa de 128.
            int maxW = 0;
            foreach (short w in _l1w) maxW = Math.Max(maxW, Math.Abs((int)w));
            _fastOut = maxW <= 128;
            Buckets = nb;
            InputBuckets = ib;
            Mirall = marca || ib > 1;
            Hidden = h; Versio++;
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    public static void Unload() => Hidden = 0;

    /// <summary>Índex de la característica de (peça, casella) des de la perspectiva de color <paramref name="persp"/>.</summary>
    static int Feature(int persp, int piece, int sq) =>
        (piece / 6 == persp ? 0 : 384) + (piece % 6) * 64 + (persp == 0 ? sq : sq ^ 56);

    /// <summary>Desplaçament de bucket i mirall de la perspectiva <paramref name="persp"/> amb el seu rei a <paramref name="ksq"/>.</summary>
    static int Off(int persp, int ksq, out int flip)
    {
        if (!Mirall) { flip = 0; return 0; }
        int r = persp == 0 ? ksq : ksq ^ 56;
        flip = (r & 7) > 3 ? 7 : 0;
        return InputBuckets == 1 ? 0 : _kb[r] * 768;
    }

    static int Feat(int persp, int piece, int sq, int off, int flip) => off + (Feature(persp, piece, sq) ^ flip);

    /// <summary>True si, en moure el rei de <paramref name="persp"/> de <paramref name="from"/> a <paramref name="to"/>, canvia el bucket o el mirall (cal recalcular aquella perspectiva).</summary>
    public static bool NeedsRefresh(int persp, int from, int to)
    {
        if (!Mirall) return false;
        return Off(persp, from, out int f1) != Off(persp, to, out int f2) || f1 != f2;
    }

    /// <summary>Canvia cada cop que es carrega una xarxa: invalida els acumuladors guardats per zona.</summary>
    public static int Versio { get; private set; }

    /// <summary>Nombre d'acumuladors a guardar per zona: 2 perspectives, buckets de rei i 2 miralls.</summary>
    public static int Zones => 4 * InputBuckets;

    /// <summary>Índex de l'acumulador guardat per a una perspectiva i la casella del seu rei.</summary>
    public static int ZonaDe(int persp, int ksq)
    {
        int off = Off(persp, ksq, out int flip);
        return (persp * InputBuckets + off / 768) * 2 + (flip != 0 ? 1 : 0);
    }

    /// <summary>Deixa una perspectiva buida (només els biaixos).</summary>
    public static void ResetPersp(Span<short> dst) => _l0b.AsSpan(0, Hidden).CopyTo(dst);

    /// <summary>Posa al dia l'acumulador guardat d'una zona: aplica només les peces que han canviat entre <paramref name="old"/> i <paramref name="now"/>.</summary>
    public static void UpdatePersp(Span<short> acc, Span<ulong> old, ReadOnlySpan<ulong> now, int persp, int ksq)
    {
        int h = Hidden, off = Off(persp, ksq, out int flip);
        for (int p = 0; p < 12; p++)
        {
            ulong treure = old[p] & ~now[p], posar = now[p] & ~old[p];
            while (treure != 0 && posar != 0)
            {
                Suma(acc, Feat(persp, p, BitOperations.TrailingZeroCount(posar), off, flip) * h, Feat(persp, p, BitOperations.TrailingZeroCount(treure), off, flip) * h);
                treure &= treure - 1; posar &= posar - 1;
            }
            for (; posar != 0; posar &= posar - 1) Suma(acc, Feat(persp, p, BitOperations.TrailingZeroCount(posar), off, flip) * h, -1);
            for (; treure != 0; treure &= treure - 1) Suma(acc, -1, Feat(persp, p, BitOperations.TrailingZeroCount(treure), off, flip) * h);
            old[p] = now[p];
        }
    }

    // acc += pesos[mes..] - pesos[menys..]; -1 vol dir cap.
    static void Suma(Span<short> acc, int mes, int menys)
    {
        int h = acc.Length, i = 0, step = Vector<short>.Count;
        if (mes >= 0 && menys >= 0)
        {
            var a = _l0w.AsSpan(mes, h); var b = _l0w.AsSpan(menys, h);
            for (; i <= h - step; i += step) (new Vector<short>(acc[i..]) + new Vector<short>(a[i..]) - new Vector<short>(b[i..])).CopyTo(acc[i..]);
            for (; i < h; i++) acc[i] += (short)(a[i] - b[i]);
        }
        else if (mes >= 0)
        {
            var a = _l0w.AsSpan(mes, h);
            for (; i <= h - step; i += step) (new Vector<short>(acc[i..]) + new Vector<short>(a[i..])).CopyTo(acc[i..]);
            for (; i < h; i++) acc[i] += a[i];
        }
        else
        {
            var b = _l0w.AsSpan(menys, h);
            for (; i <= h - step; i += step) (new Vector<short>(acc[i..]) - new Vector<short>(b[i..])).CopyTo(acc[i..]);
            for (; i < h; i++) acc[i] -= b[i];
        }
    }

    /// <summary>Carrega una xarxa aleatòria (només per a proves): coherència entre l'acumulador incremental i el calculat de zero.</summary>
    public static bool LoadSynthetic(int inputBuckets, int hidden, int seed, bool mirall = false)
    {
        int nb = 8;
        var rng = new Random(seed);
        var s = new short[768 * inputBuckets * hidden + hidden + 2 * nb * hidden + nb];
        for (int i = 0; i < s.Length; i++) s[i] = (short)rng.Next(-60, 61);
        var raw = new byte[(s.Length * 2 + 63) / 64 * 64];
        Buffer.BlockCopy(s, 0, raw, 0, s.Length * 2);
        if (mirall) raw = raw.Concat(MarcaMirall).ToArray();
        return Parse(raw, out _);
    }

    /// <summary>Posa l'acumulador a punt per a una posició buida: només els biaixos, per a les dues perspectives.</summary>
    public static void Reset(Span<short> acc)
    {
        for (int c = 0; c < 2; c++) _l0b.AsSpan(0, Hidden).CopyTo(acc.Slice(c * Hidden, Hidden));
    }

    public static void Add(Span<short> acc, int piece, int sq, int k0, int k1)
    {
        int h = Hidden;
        for (int c = 0; c < 2; c++)
        {
            var dst = acc.Slice(c * h, h);
            int off = Off(c, c == 0 ? k0 : k1, out int flip);
            var w = _l0w.AsSpan(Feat(c, piece, sq, off, flip) * h, h);
            for (int i = 0; i < h; i++) dst[i] += w[i];
        }
    }

    /// <summary>
    /// Acumulador d'una jugada a partir del de la posició anterior, en una sola passada:
    /// dst = src + pesos(afegides) - pesos(tretes). <paramref name="adds"/> i <paramref name="subs"/>
    /// són parells (peça, casella): 1 o 2 afegides i 1 o 2 tretes.
    /// </summary>
    public static void ApplyDelta(ReadOnlySpan<short> src, Span<short> dst, ReadOnlySpan<int> adds, ReadOnlySpan<int> subs, int k0, int k1, int omet = 0)
    {
        int h = Hidden, step = Vector<short>.Count;
        if (Vector256.IsHardwareAccelerated && h % 16 == 0)
        {
            // Camí ràpid: vectors de 256 bits llegits i escrits per referència, sense crear un tros de Span
            // (amb la seva comprovació de límits) a cada pas. Fa les mateixes sumes que el camí genèric de sota.
            ref short w = ref MemoryMarshal.GetArrayDataReference(_l0w);
            for (int c = 0; c < 2; c++)
            {
                if ((omet >> c & 1) != 0) continue; // perspectiva que es recalcula a part
                int off = Off(c, c == 0 ? k0 : k1, out int flip);
                ref short s = ref MemoryMarshal.GetReference(src.Slice(c * h, h));
                ref short d = ref MemoryMarshal.GetReference(dst.Slice(c * h, h));
                ref short a0 = ref Unsafe.Add(ref w, Feat(c, adds[0], adds[1], off, flip) * h);
                ref short s0 = ref Unsafe.Add(ref w, Feat(c, subs[0], subs[1], off, flip) * h);
                if (adds.Length == 2 && subs.Length == 2)
                {
                    for (nuint i = 0; i < (nuint)h; i += 16)
                        (Vector256.LoadUnsafe(ref s, i) + Vector256.LoadUnsafe(ref a0, i) - Vector256.LoadUnsafe(ref s0, i)).StoreUnsafe(ref d, i);
                }
                else if (adds.Length == 2)
                {
                    ref short s1 = ref Unsafe.Add(ref w, Feat(c, subs[2], subs[3], off, flip) * h);
                    for (nuint i = 0; i < (nuint)h; i += 16)
                        (Vector256.LoadUnsafe(ref s, i) + Vector256.LoadUnsafe(ref a0, i) - Vector256.LoadUnsafe(ref s0, i) - Vector256.LoadUnsafe(ref s1, i)).StoreUnsafe(ref d, i);
                }
                else
                {
                    ref short a1 = ref Unsafe.Add(ref w, Feat(c, adds[2], adds[3], off, flip) * h);
                    ref short s1 = ref Unsafe.Add(ref w, Feat(c, subs[2], subs[3], off, flip) * h);
                    for (nuint i = 0; i < (nuint)h; i += 16)
                        (Vector256.LoadUnsafe(ref s, i) + Vector256.LoadUnsafe(ref a0, i) + Vector256.LoadUnsafe(ref a1, i) - Vector256.LoadUnsafe(ref s0, i) - Vector256.LoadUnsafe(ref s1, i)).StoreUnsafe(ref d, i);
                }
            }
            return;
        }
        for (int c = 0; c < 2; c++)
        {
            if ((omet >> c & 1) != 0) continue;
            int off = Off(c, c == 0 ? k0 : k1, out int flip);
            var s = src.Slice(c * h, h);
            var d = dst.Slice(c * h, h);
            var a0 = _l0w.AsSpan(Feat(c, adds[0], adds[1], off, flip) * h, h);
            var s0 = _l0w.AsSpan(Feat(c, subs[0], subs[1], off, flip) * h, h);
            int i = 0;
            if (adds.Length == 2 && subs.Length == 2)
            {
                // Cas habitual (jugada sense captura): una afegida i una treta.
                for (; i <= h - step; i += step)
                    (new Vector<short>(s[i..]) + new Vector<short>(a0[i..]) - new Vector<short>(s0[i..])).CopyTo(d[i..]);
                for (; i < h; i++) d[i] = (short)(s[i] + a0[i] - s0[i]);
            }
            else if (adds.Length == 2)
            {
                // Captura: una afegida i dues tretes.
                var s1 = _l0w.AsSpan(Feat(c, subs[2], subs[3], off, flip) * h, h);
                for (; i <= h - step; i += step)
                    (new Vector<short>(s[i..]) + new Vector<short>(a0[i..]) - new Vector<short>(s0[i..]) - new Vector<short>(s1[i..])).CopyTo(d[i..]);
                for (; i < h; i++) d[i] = (short)(s[i] + a0[i] - s0[i] - s1[i]);
            }
            else
            {
                // Enroc: dues afegides i dues tretes.
                var a1 = _l0w.AsSpan(Feat(c, adds[2], adds[3], off, flip) * h, h);
                var s1 = _l0w.AsSpan(Feat(c, subs[2], subs[3], off, flip) * h, h);
                for (; i <= h - step; i += step)
                    (new Vector<short>(s[i..]) + new Vector<short>(a0[i..]) + new Vector<short>(a1[i..]) - new Vector<short>(s0[i..]) - new Vector<short>(s1[i..])).CopyTo(d[i..]);
                for (; i < h; i++) d[i] = (short)(s[i] + a0[i] + a1[i] - s0[i] - s1[i]);
            }
        }
    }

    /// <summary>
    /// Bucket de sortida d'una posició: per nombre total de peces (reis inclosos), de 2 a 32, en <see cref="Buckets"/> trams iguals.
    /// Ha de coincidir amb <c>MaterialCount</c> de bullet: (peces - 2) / (32 / Buckets).
    /// </summary>
    public static int BucketOf(int pieceCount) => Buckets == 1 ? 0 : Math.Clamp((pieceCount - 2) / (32 / Buckets), 0, Buckets - 1);

    /// <summary>Avaluació en centipeons des del bàndol que juga. <paramref name="bucket"/>: vegeu <see cref="BucketOf"/>.</summary>
    public static int Evaluate(ReadOnlySpan<short> acc, int side, int bucket = 0)
    {
        int h = Hidden;
        int wo = bucket * 2 * h; // desplaçament dels pesos de sortida d'aquest bucket
        var us = acc.Slice(side * h, h);
        var them = acc.Slice((side ^ 1) * h, h);
        long sum = 0;
        int i = 0;
        if (_fastOut && Avx2.IsSupported && h % 16 == 0)
        {
            // SCReLU amb AVX2, 16 neurones per instrucció: a * w cap en i16 (a ≤ 255, |w| ≤ 128, comprovat en carregar)
            // i madd fa (a * w) * a i suma les parelles veïnes en i32. Dona el mateix resultat que el camí genèric.
            ref short usR = ref MemoryMarshal.GetReference(us);
            ref short themR = ref MemoryMarshal.GetReference(them);
            ref short wR = ref _l1w[wo];
            var zero = Vector256<short>.Zero;
            var qa = Vector256.Create((short)Qa);
            var vsum = Vector256<int>.Zero;
            for (; i < h; i += 16)
            {
                var a = Avx2.Min(Avx2.Max(Vector256.LoadUnsafe(ref usR, (nuint)i), zero), qa);
                var b = Avx2.Min(Avx2.Max(Vector256.LoadUnsafe(ref themR, (nuint)i), zero), qa);
                var wa = Vector256.LoadUnsafe(ref wR, (nuint)i);
                var wb = Vector256.LoadUnsafe(ref wR, (nuint)(h + i));
                vsum = Avx2.Add(vsum, Avx2.MultiplyAddAdjacent(Avx2.MultiplyLow(a, wa), a));
                vsum = Avx2.Add(vsum, Avx2.MultiplyAddAdjacent(Avx2.MultiplyLow(b, wb), b));
            }
            sum = Vector256.Sum(vsum);
        }
        else if (Vector.IsHardwareAccelerated && h % Vector<short>.Count == 0)
        {
            // SCReLU amb vectors: clamp a [0, QA], a² (≤ 65025) en i32 i producte amb el pes (i16 -> i32).
            var zero = Vector<short>.Zero;
            var qa = new Vector<short>(Qa);
            var vsum = Vector<int>.Zero;
            for (; i < h; i += Vector<short>.Count)
            {
                var a = Vector.Min(Vector.Max(new Vector<short>(us[i..]), zero), qa);
                var b = Vector.Min(Vector.Max(new Vector<short>(them[i..]), zero), qa);
                var wa = new Vector<short>(_l1w.AsSpan(wo + i));
                var wb = new Vector<short>(_l1w.AsSpan(wo + h + i));
                Vector.Widen(a, out var a0, out var a1);
                Vector.Widen(b, out var b0, out var b1);
                Vector.Widen(wa, out var wa0, out var wa1);
                Vector.Widen(wb, out var wb0, out var wb1);
                vsum += a0 * a0 * wa0 + a1 * a1 * wa1 + b0 * b0 * wb0 + b1 * b1 * wb1;
            }
            sum = Vector.Sum(vsum);
        }
        else
        {
            for (; i < h; i++)
            {
                int a = Math.Clamp((int)us[i], 0, Qa);
                int b = Math.Clamp((int)them[i], 0, Qa);
                sum += a * a * _l1w[wo + i] + b * b * _l1w[wo + h + i];
            }
        }
        sum /= Qa;
        sum += _l1b[bucket];
        return (int)(sum * Scale / (Qa * Qb));
    }
}
