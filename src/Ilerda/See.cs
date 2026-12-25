using System.Numerics;

namespace Ilerda;

/// <summary>
/// SEE (static exchange evaluation): quant material es guanya o es perd amb la seqüència de captures
/// en una casella, si cada bàndol recaptura sempre amb la peça de menys valor i pot plantar-se quan vol.
/// No mira clavades ni escacs; les peces lliscants amagades darrere d'una altra (raigs X) sí que compten.
/// </summary>
public static class See
{
    // El rei val molt: només pot recapturar si el rival ja no té cap atacant.
    static readonly int[] Val = { 100, 320, 330, 500, 900, 20000 };

    /// <summary>Cert si la captura perd material. Les promocions i les jugades que no capturen no es consideren.</summary>
    public static bool Loses(Position pos, int m)
    {
        if (MoveGen.Promo(m) != 0) return false;
        int from = MoveGen.From(m), to = MoveGen.To(m);
        bool ep = MoveGen.Flag(m) == MoveGen.FlagEp;
        int victim = ep ? Pc.Pawn : pos.Board[to] == -1 ? -1 : pos.Board[to] % 6;
        if (victim < 0) return false;
        // Capturar una peça que val tant o més que la que captura no pot perdre material.
        if (Val[pos.Board[from] % 6] <= Val[victim]) return false;
        return Evaluate(pos, m) < 0;
    }

    public static int Evaluate(Position pos, int m)
    {
        int from = MoveGen.From(m), to = MoveGen.To(m);
        bool ep = MoveGen.Flag(m) == MoveGen.FlagEp;
        Span<int> gain = stackalloc int[34];
        gain[0] = ep ? Val[Pc.Pawn] : pos.Board[to] == -1 ? 0 : Val[pos.Board[to] % 6];

        ulong occ = pos.Occ ^ (1UL << from);
        if (ep) occ ^= 1UL << (to ^ 8); // el peó capturat al pas és a la fila de sortida, columna d'arribada

        var bb = pos.Bb;
        ulong diagonal = bb[Pc.Bishop] | bb[6 + Pc.Bishop] | bb[Pc.Queen] | bb[6 + Pc.Queen];
        ulong straight = bb[Pc.Rook] | bb[6 + Pc.Rook] | bb[Pc.Queen] | bb[6 + Pc.Queen];
        ulong attackers = (Attacks.Pawn[64 + to] & bb[Pc.Pawn])
                        | (Attacks.Pawn[to] & bb[6 + Pc.Pawn])
                        | (Attacks.Knight[to] & (bb[Pc.Knight] | bb[6 + Pc.Knight]))
                        | (Attacks.King[to] & (bb[Pc.King] | bb[6 + Pc.King]))
                        | (Attacks.Bishop(to, occ) & diagonal)
                        | (Attacks.Rook(to, occ) & straight);

        int onSquare = Val[pos.Board[from] % 6];
        int side = (pos.Board[from] / 6) ^ 1;
        int d = 0;
        while (d < 32)
        {
            attackers &= occ;
            ulong mine = 0;
            int piece = 0;
            for (; piece < 6; piece++)
            {
                mine = attackers & bb[side * 6 + piece];
                if (mine != 0) break;
            }
            if (mine == 0) break;
            // El rei no pot capturar una casella que encara defensa el rival.
            if (piece == Pc.King)
            {
                ulong theirs = 0;
                for (int p = 0; p < 6; p++) theirs |= attackers & bb[(side ^ 1) * 6 + p];
                if (theirs != 0) break;
            }

            d++;
            gain[d] = onSquare - gain[d - 1];
            onSquare = Val[piece];
            occ ^= 1UL << BitOperations.TrailingZeroCount(mine);
            // En treure una peça poden aparèixer atacants lliscants que hi havia darrere.
            attackers |= (Attacks.Bishop(to, occ) & diagonal) | (Attacks.Rook(to, occ) & straight);
            side ^= 1;
        }

        // Cap enrere: cada bàndol tria entre recapturar o plantar-se.
        while (d > 0)
        {
            gain[d - 1] = -Math.Max(-gain[d - 1], gain[d]);
            d--;
        }
        return gain[0];
    }
}
