# Canvis

## 0.18.0 — Xarxa de 1024 neurones amb mirall

**Problema.** La xarxa incrustada era encara la de 256 neurones de la 0.16.0, mentre que les proves amb xarxes més grans guanyaven partides.

**Canvi.**

- **Xarxa 768 → 1024 (×2) → 1**, amb els mateixos 8 buckets de sortida i SCReLU. Entrenada només amb posicions pròpies, 200 superbatches i WDL 0,5. Ocupa 1,6 MB dins de l'executable.
- **Mirall horitzontal:** si el rei propi és a les columnes e-h, aquella perspectiva es mira girada. Quan el rei creua el centre, l'acumulador no es torna a sumar sencer: es recupera l'últim de la mateixa zona i s'hi apliquen només les peces que han canviat.
- **Paràmetres ajustats per a aquesta xarxa**, amb 11.777 parelles de partides: `EvalScale` 100 → 102, `SeeCap` 80 → 100, `AspDelta` 22 → 16 i `CorrNp` 50 → 25.
- `test` comprova també que l'acumulador incremental coincideix amb el calculat de zero, amb xarxes aleatòries: normal, amb mirall i amb buckets de rei.

**Resultat.** Cada pas es va mesurar contra l'anterior (autojoc, 5+0,05, un fil):

| Pas | Partides | Elo |
|---|---|---|
| Xarxa de 1024 amb mirall (96 superbatches) contra la de 768 sense | 1.743 | +24,6 ± 9,8 |
| La mateixa, més entrenada (200 superbatches) | 1.454 | +10,9 ± 11,8 |
| Aquesta versió contra la de 96 superbatches, amb els paràmetres ajustats | 5.954 | +8,8 ± 5,1 |

Els passos se solapen i no s'han de sumar. Contra la 0.17.1 publicada: **+101 ± 26 Elo** (+117 =173 −24 en 314 partides, cada versió amb la seva xarxa incrustada; el matx es va aturar quan el resultat ja era clar).

**Provat i no adoptat.** Xarxes amb 10 buckets de rei (−39 ± 21 Elo contra la de 768), escalar l'avaluació pel material que queda o pel comptador de les 50 jugades, i *contempt* (sense cap guany mesurable).

**Compatibilitat.** `bench 12` passa de 536.783 a 605.367 nodes perquè canvien la xarxa i els paràmetres. Si es carrega una xarxa antiga amb `EvalFile`, cal posar `EvalScale` a 100.

## 0.17.1 — El mat que acabava en taules

**Problema.** En una partida de torneig a Lichess, amb dama, alfil i cavall contra un rei gairebé sol, el motor anunciava «mat en 4», «mat en 3», «mat en 4»... i va acabar en taules per triple repetició. Dues causes:

- La cerca s'aturava al primer «mat en N», encara que només vingués de la taula de transposició i no s'hagués cercat fins al final.
- La taula no sap quines posicions ja han sortit a la partida: a tocar de l'arrel, amagava que el rival podia repetir per tercer cop.

**Canvi.**

- L'aprofundiment només s'atura per un mat quan la profunditat arriba fins al final del mat (`MateProven`).
- Si alguna posició ja ha sortit dues vegades des de l'última jugada irreversible (`HasTwofoldInHistory`), les dues primeres jugades de la cerca no es tallen amb la taula.

**Resultat.**

- La posició de la partida, 12 intents: la 0.17.0 permet les taules en 6, i aquesta versió en cap.
- Posicions guanyades del mateix torneig, acabades contra Stockfish: de 33 a 34 mats de 34.
- Sense pèrdua de força contra la 0.17.0 (5+0,05, un fil, xarxa de 512): +122 =606 −110 en 838 partides, +5 ± 12 Elo. És una correcció, no una millora de força mesurable. El matx es va aturar abans de les 1.000 partides previstes.

**Neteja.** S'han tret 23 opcions d'idees provades i no adoptades a la 0.17.0 (`CapHist`, `LmrCap`, `FutLmr`, `QsFut`, `MatScale`, `RfpSoft`, `IirCut`, `ContLmr`, `QsEvas`, `Fifty`, `PcSee`, `EvalHist`, `Threat`, `ChkOrd`, `TtHist`, `Deeper`, `CutCnt`, `TtCap`, `Prior`, `NodeTm`, `ContCorr`, `LmrAll` i `CheckExt`). El codi continua a l'historial de git. La cerca és idèntica: `bench 12` fa els mateixos 536.783 nodes.

## 0.17.0 — Cerca més selectiva i més ràpida

**Problema.** Les derrotes del bot eren graduals, sense grans errors: només el 18 % de la probabilitat de guanyar que es perdia venia d'errors grossos. I per arribar a profunditat 16 (24 posicions, un fil) l'Ilerda mirava 6,6 M de posicions, moltes més que els motors forts.

**Canvi.** Totes són idees conegudes de la programació d'escacs, amb codi propi. Cada una té una opció UCI per apagar-la o ajustar-la.

- **Poda per SEE a la cerca principal** (`SeeQuiet`, `SeeCap`): fora de PV i d'escac, no es cerquen les tranquil·les que deixen massa material ni les captures que en perden massa, segons la profunditat.
- **History més ràpid** (`HistBonus`): el bonus creix en proporció a la profunditat (màxim 1500) i no amb el quadrat, que a poca profunditat gairebé no ensenyava res.
- **History de continuació** (`ContHist`) per ordenar: té en compte la jugada anterior del rival i la pròpia d'abans.
- **Poda de tranquil·les amb mal history** (`HistPrune`).
- **ProbCut** (`ProbCut`): si una captura ja supera beta amb marge en una cerca molt reduïda, es talla.
- **Null move** més profunda (`NullDeep`) i només on s'espera un tall (`NmpCut`): la cerca ara sap si espera que un node talli.
- **Correcció de l'avaluació** també segons les peces de cada bàndol (`CorrNp`), no només els peons, i també a la quiescència (`QsCorr`).
- **Taula de transposició:** quan cap jugada no supera alfa, ja no s'hi desa una "millor jugada" arbitrària (`TtFail`).
- **Escacs:** ja no s'allarga cada escac; només es resol amb totes les fugides quan arriba a l'horitzó.
- **Velocitat, sense canviar la cerca:** cada bloc de la taula ocupa una línia de memòria cau i es demana per endavant (*prefetch*), el SEE es calcula quan toca provar la captura i no per a totes, i l'escac es recorda entre el pare i el fill. Amb el mateix desempat entre jugades iguals, els nodes són idèntics.
- **Avaluació més fina amb la taula** (`TtEval`): si la puntuació desada és una cota coherent, afina l'avaluació estàtica.
- **Quiescència** (`QsSoft`): torna la puntuació trobada i no el límit de la finestra.
- **Improving** (`Improving`), **razoring** (`Razor`) i **extensions singulars** dobles i negatives (`SingExt`).
- **Marges afinats:** `LmrDiv` 222, `RfpMargin` 82, `SingDepth` 7, `CorrWeight` 50 i finestra d'aspiració de ±22 (`AspDelta`).
- **Rellotge** (`MoveLag`, 0 per defecte): reserva el retard de la xarxa de les jugades que falten (unes 40). És per a partides sense increment a Lichess.

**Resultat** (autojoc, un fil, xarxa de 512). La versió s'ha fet en dos passos:

| Prova | Ritme | Partides | Resultat | Elo |
|---|---|---|---|---|
| Primera versió contra la 0.16.3 | 3+0,03 | 160 | +43 =93 −24 | +41 ± 35 |
| Primera versió contra la 0.16.3 | 10+0,1 | 66 | +27 =33 −6 | +115 ± 60 |
| Primera versió, ja amb la millora de velocitat, contra la 0.16.3 | 5+0,05 | 113 | +45 =59 −9 | +115 (de +72 a +161) |
| **Versió final contra la primera versió** | 5+0,05 | 808 | +248 =501 −59 | **+83 ± 15** |

L'autojoc exagera, i la versió final no s'ha enfrontat directament a la 0.16.3 ni a cap rival extern. La primera versió, contra Stockfish limitat a `UCI_Elo` 3190 (5+0,05), va fer el 45,7 % en 127 partides i la 0.16.3, el 42,1 % en 126: a favor, però dins del marge d'error.

**`MoveLag` a 1+0**, amb 200 ms de retard simulat per jugada: +31 =97 −6 contra el mateix motor sense la reserva, que va perdre 30 de les 134 partides per temps; amb la reserva, cap.

**Com s'ha triat.** En lloc d'un matx per idea, cada parella de partides enfronta una combinació a l'atzar de les idees contra la combinació contrària, de manera que cada partida dona informació de totes alhora. Després es calcula l'efecte de cada una amb una regressió i la combinació triada es confirma amb un matx directe. L'afinament final són dues tandes, de 14.486 i 12.768 partides.

**Provat i no adoptat:** reduir també les captures tardanes, una poda de futilitat a la quiescència, el history de continuació a la LMR (`ContLmr`), `EvalHist`, `NodeTm`, `ContCorr`, `CutCnt`, `Deeper` i altres. Les opcions hi eren, apagades, fins a la 0.17.1.

## 0.16.3 — Poda de jugades tardanes (LMP)

- A profunditat ≤ 4, fora de PV i d'escac, les jugades tranquil·les a partir de la `3 + profunditat²` es tracten com les fútils. És la variant suau que havia quedat pendent a la 0.13.2.
- **Resultat** contra la 0.16.2 (10+0,1, xarxa de 512): +268 =1017 −213 en 1.498 partides, +12,8 ± 10 Elo (SPRT [0, 10] acceptat), sense derrotes per temps.
- `bench 12` fa 5.839.193 nodes.
- **Provat i no adoptat** contra aquesta versió (10+0,1): history de continuació a l'LMR (no millora), LMR a la línia principal (igualat), *improving* (−19 ± 18 Elo), tres correccions menors de la cerca (−3 ± 10) i una *null move* més profunda (+4,6 ± 6 en 4.000 partides, sense decisió).
- **Limitació coneguda.** A 5+0 sense increment, en partides molt llargues (cap a la jugada 140) el motor pot quedar-se sense rellotge a Lichess.

## 0.16.2 — SEE a la quiescència i a l'ordenació

- `See.cs`: *static exchange evaluation*. Les captures que perden material no es cerquen a la quiescència i a la cerca principal van darrere de les jugades tranquil·les.
- **Resultat** contra la 0.16.1 (10+0,1, xarxa de 512, un fil): +65 =183 −28 en 276 partides, +47 ± 24 Elo (SPRT [0, 10] acceptat). Un primer matx, aturat a 537 partides sense decisió, donava +106 =351 −80 (uns +17): el guany real és probablement més petit que +47.
- `bench 12` fa 10.569.965 nodes.

## 0.16.1 — Ponder (pensar durant el torn del rival)

**Problema.** A 5+0 el motor no feia res mentre l'rival pensava: tot aquest temps (la meitat de la partida) es perdia. Amb una CPU de 6 nuclis o més hi ha capacitat de sobra per seguir cercant.

**Canvi.**

- **UCI:** nova opció `Ponder` (check, per defecte `false`), `go ponder` i `ponderhit`, i `bestmove X ponder Y`.
- **Jugada prevista (`Y`):** la que la taula de transposició recorda per a la posició després de `X` (la PV només desa la primera jugada). Es comprova que sigui legal; si no n'hi ha, es dona `bestmove X` sense `ponder`.
- **`go ponder`:** cerca sense límit de temps; el temps real (límit dur i temps òptim) es guarda i s'aplica en rebre `ponderhit`, comptat des d'aquell moment (`Search.PonderHit`). `stop` talla la cerca a l'instant. Si la cerca acaba abans de `ponderhit` (per exemple, mat vist), el motor espera abans de respondre.
- **Estabilitat de la jugada:** ara es compta sempre (abans només amb temps), de manera que en rebre `ponderhit` la cerca ja sap si la jugada és estable.
- Sense `go ponder`, la cerca hauria de ser la de sempre (`bench 12` fa 10.965.101 nodes, la mateixa signatura que la 0.16.0: comprovat).

**Resultat.** Prova de protocol UCI amb un script (7 comprovacions: opció declarada, `bestmove` amb `ponder` legal, no respon abans de `ponderhit`, respon poc després de `ponderhit`, `stop` immediat, cerca normal després d'una jugada fallada, cerca que acaba aviat) i matx de comprovació contra la 0.16.0 (5+0,05, 4 simultànies, 1 fil, `tools/obertures.epd`, 400 partides, cutechess amb `ponder`): **+120 =232 −48, 59,0 %, +63 ± 22 Elo**, sense derrotes per temps ni jugades il·legals. **Això no mesura el guany real**: a cutechess els dos motors comparteixen CPU i el que pensa en el torn de l'altre usa nuclis lliures. El guany veritable només es veurà a Lichess (`ponder: true` a `lichess-bot`).

**Correcció del temps.** En rebre `ponderhit`, al límit dur i al temps òptim se'ls descompta part del que ja s'ha pensat: sense això el motor gastava més rellotge que sense ponder (9 derrotes per temps en 200 partides a 30+0). Amb la correcció: +49 =132 −19 en 200 partides a 30+0, +52 ± 28 Elo, cap derrota per temps.

## 0.16.0 — Xarxa nova entrenada amb 518 M de posicions de la 0.15.3

**Problema.** La xarxa de la 0.15.x s'havia entrenat amb dades generades per motors molt anteriors (0.6.1–0.10.0, 8.000 nodes i obertures limitades). Les etiquetes venien d'un motor d'uns 2400–2500 Elo, i això limitava el sostre de l'avaluació. L'anàlisi de les derrotes de la 0.15.3 mostrava que la xarxa es refiava de posicions de mig joc que no es guanyen.

**Canvi.**

- **Dades noves:** 526,7 M de posicions generades per la 0.15.3 (`datagen`, 5.000 nodes, obertures del llibre i aleatòries, a dos ordinadors), passades per `tools/prepara` (dedup + barrejat en trossos): 518,1 M d'úniques. A més, es conserven les 109 M velles (amb la puntuació corregida amb taules de finals), barrejades i intercalades amb les noves (`bullet-utils interleave`).
- **Mateixa arquitectura:** 768 → 256 (×2) → 1 amb 8 buckets de sortida i SCReLU. Canvia només el volum de dades i la durada: 48 superbatches (≈7,6 passades) a una T4 de Kaggle, amb el cuaderno `tools/nnue/ilerda-train-mix.ipynb` (xarxa `ilerda-256-b8-mix-sb48`). L'entrenament s'ha automatitzat amb el CLI de Kaggle.
- **La signatura del `bench` canvia:** `bench 12` fa 10.965.101 nodes (abans 10.877.675), perquè canvia l'avaluació. Velocitat: uns 3,1 M de nodes per segon al Ryzen 5 5600G, sense càrrega.

**Resultat.** Matx contra la 0.15.3 (5+0,05, 6 simultànies, `tools/obertures.epd`, un fil): **+1965 =915 −159 en 3.039 partides, 79,7 %, uns +237 ± 11 Elo** (95 %). El matx es va aturar a les 3.039 de 5.000 previstes (el procés de cutechess va morir) i no es va reprendre: el marge ja és prou estret. És autojoc: contra motors externs el guany serà menor i encara no s'ha mesurat.

Primera xarxa nova (`sb40`, 40 superbatches només amb dades noves) contra la 0.15.3: +228,6 ± 8,7 Elo (5.000 partides). La mescla amb les velles hi suma +19,5 ± 14,5 (1.000 partides, `mix-sb48` contra `sb40`).

**Provat i no adoptat.**

- **Correcció amb taules Syzygy de les dades noves** (`ilerda tbrelabel`: el resultat passa a ser el WDL exacte per a posicions de 6 peces o menys; canvia el resultat del 31 % d'aquestes posicions): amb 16 M de posicions de final generades amb taules (`datagen --finals`), la xarxa queda **−19,8 ± 14,3 Elo** contra la mezclada; sense els finals, **−4,5 ± 14,2** (1.000 partides cada una). Els mats de peces (KQK) milloren, però no es tradueix en Elo mesurable.
- **Reestudiar posicions de final amb més nodes** (`ilerda relabel` a 5.000 i 20.000 nodes): les puntuacions no canvien (mediana 490 → 496); el que canvia entre xarxes és l'escala. Amb 5.000 nodes: ≈+1 Elo en 2.099 partides.
- El codi d'aquestes proves es conserva (`relabel` amb `--peces/--sospita/--xarxa/--syzygy`, `datagen --finals --syzygy`, `tools/match-xarxa.ps1 -XarxaBase`).

## 0.15.3 — Segona ronda de velocitat

**Problema.** Després de la 0.15.2 quedaven costos fixos a cada node que no depenen de la xarxa: l'actualització de l'acumulador trossejava un `Span` a cada pas del bucle, les taules de la cerca eren arrays de diverses dimensions (lents a .NET), es generaven i puntuaven totes les jugades abans de provar la de la taula de transposició (que és la que talla gairebé sempre), i la futility feia la jugada i la desfeia només per saber si era legal i si donava escac.

**Canvi.**

- **`Nnue.ApplyDelta` amb vectors de 256 bits llegits per referència** (`Vector256.LoadUnsafe` / `StoreUnsafe`), sense crear un tros de `Span` amb la seva comprovació de límits a cada pas. El camí amb `Vector<T>` es conserva per a les CPU sense vectors de 256 bits. És el canvi que més dona: +9,6 % de nodes per segon tot sol.
- **Arrays d'una sola dimensió:** `_history`, `_killers`, `_lmr` i `_corr` a la cerca, `ZPiece` a `Position` i `Attacks.Pawn`. `Magic` passa de classe a `struct`, i així cada consulta d'atacs de peça lliscant s'estalvia un salt de punter. +3 %.
- **La jugada de la taula de transposició es prova abans de generar les altres**, a `Negamax` i a `Quiesce`. `MoveGen.PseudoLegal` reconstrueix la jugada completa (la taula no en desa l'indicador) i comprova que el generador l'hauria produït; a la quiescència només si és captura, captura al pas o promoció.
- **Futility sense fer la jugada:** `Position.QuietLegal` i `Position.QuietGivesCheck` miren la legalitat i l'escac (directe i a la descoberta) d'una jugada tranquil·la sense moure-la. L'enroc continua pel camí antic.
- Provat i retirat: desar el resultat d'`InCheck` per posició no donava cap guany mesurable.

**La signatura del bench canvia:** `bench 12` fa 10.877.675 nodes (abans 10.841.872, +0,33 %). La causa és una sola: ara les jugades es puntuen després de cercar la de la taula, i per tant amb la *history* que aquell subarbre ja ha actualitzat. Una variant temporal que puntuava abans, com la 0.15.2, dona els 10.841.872 nodes de sempre: `PseudoLegal`, `QuietLegal` i `QuietGivesCheck` són, doncs, exactament equivalents al codi anterior.

**Resultat.** Uns **+16 %** de nodes per segon respecte de la 0.15.2 (entre +14 % i +19 % segons la passada; ≈2,8 M contra ≈2,45 M al Ryzen 5 5600G), i uns +48 % respecte de la 0.15.1.

Matx contra la 0.15.2 (5.000 partides a 5+0,05, 6 simultànies, `tools/obertures.epd`, un fil): +1485 =2664 −851, 56,3 %, **+44,3 ± 6,6 Elo**. Una sola derrota per temps (de la 0.15.2, partida 341). La profunditat mitjana passa d'11,61 a 11,92. Com a la 0.15.2, és més del que s'espera de la velocitat sola, i a ritmes més lents el guany serà més petit; no s'ha mesurat contra motors externs.

**Anàlisi de les partides** (des del punt de vista de la 0.15.3):

- **Les derrotes es decideixen aviat.** El punt a partir del qual l'avaluació ja no torna a passar de −0,5 arriba amb 20 peces o més en el 80 % de les 851 derrotes (46 % amb 26 o més) i abans de la jugada 30 en el 78 %. Només el 4 % es decideixen amb 12 peces o menys.
- **En el 20 % de les derrotes s'havia arribat a veure +1,0 o més**, i en el 6 %, +2,0 o més.
- **L'avaluació oscil·la molt a les taules.** De 2.664 taules, només 73 es queden sempre entre −0,5 i +0,5; en el 32 % la 0.15.3 va arribar a veure +2,0 o més (19 %, +3,0 o més) i en el 26 %, −2,0 o menys. En 911 taules algun dels dos bàndols va veure 3,0 o més, i en 475 d'elles el pic és amb 13 peces o més. La xarxa continua massa segura de posicions que no es guanyen.
- Per parelles d'obertura (les dues partides amb colors canviats): 122 guanyades 2–0, 469 per 1,5, 619 empatades, 245 per 0,5 i 43 perdudes 0–2.

Com que els dos bàndols tenen la mateixa xarxa i la mateixa cerca, aquesta anàlisi no veu els defectes que comparteixen.

## 0.15.2 — NNUE més ràpida: acumulador mandrós i producte final amb AVX2

**Problema.** La cerca feia feina de la xarxa que després no es feia servir: `MakeMove` actualitzava l'acumulador (2 × 256 valors) a cada jugada, també a les que es podaven tot seguit per futility o que es tallaven per la taula de transposició sense arribar a avaluar. A més, el producte final de la xarxa eixamplava els valors a 32 bits abans de multiplicar, i cada node posava a zero uns 2,8 KB de llistes de jugades que s'escriuen abans de llegir-les.

**Canvi.** La cerca i l'avaluació donen exactament els mateixos resultats; només canvia el temps que triguen.

- **Acumulador mandrós** (`Position.cs`). `MakeMove` només apunta quines característiques (peça, casella) s'afegeixen i es treuen. L'acumulador es calcula quan l'avaluació el demana (`Position.Acc`): a partir de l'últim calculat s'apliquen els canvis pendents, una passada per jugada. Les jugades podades, les il·legals i els nodes que es resolen amb la taula de transposició ja no paguen l'actualització.
- **Producte final amb AVX2** (`Nnue.Evaluate`). 16 neurones per instrucció: `a · w` en 16 bits (`MultiplyLow`) i després `(a · w) · a` sumant parelles veïnes en 32 bits (`MultiplyAddAdjacent`). Només val si `a · w` cap en 16 bits, és a dir, si cap pes de sortida passa de 128 en valor absolut (l'activació és ≤ 255); es comprova en carregar la xarxa i, si no es compleix o la CPU no té AVX2, es fa servir el camí anterior amb `Vector<T>`, que es conserva.
- **`[SkipLocalsInit]`** a `Negamax` i `Quiesce`: les llistes de jugades i de puntuacions (`stackalloc`) ja no es posen a zero a cada node. Només en aquests dos mètodes, no a tot el projecte, per no tocar el lector de taules Syzygy.

**Resultat.** `bench 12` fa els mateixos 10.841.872 nodes i passa d'uns 1,81 M a uns 2,31 M de nodes per segon (**+28 %**; tres passades alternades amb la 0.15.1 al mateix ordinador, Ryzen 5 5600G).

Matx contra la 0.15.1 (5+0,05, 6 simultànies, `tools/obertures.epd`, un fil): +1667 =2224 −681 en 4.572 partides, 60,8 %, **+76,1 ± 7,2 Elo**. El matx era de 5.000 partides i es va tallar a la 4.572 perquè es va apagar l'ordinador; cap derrota per temps ni cap jugada il·legal. A les 369 partides anava a +75 i a les 1.063 a +80: no s'ha mogut gaire en tot el matx.

És més del que s'esperava d'un 28 % de velocitat (uns +20 a +30 Elo). A 5+0,05 cada jugada dura unes dècimes de segon i la velocitat hi pesa molt, i l'autojoc exagera les millores; a ritmes més lents el guany serà més petit. No s'ha mesurat contra motors externs.

## 0.15.1 — Executables per a tornejos

**Problema.** La 0.15.0 no estava preparada per enviar-la a les llistes de proves (CCRL, CEGT): no hi havia executables publicats i el límit de `Hash` era baix per a les màquines de torneig.

**Canvi.**

- `Hash` fins a 16.384 MB (el límit de mida dels arrays de .NET) i opció nova `Clear Hash` (botó: buida la taula de transposició i les taules d'història).
- `tools/publicar.ps1`: executables autocontinguts d'un sol fitxer per a Windows x64 i Linux x64 a `dist/`, amb la llicència i els avisos de tercers.
- La integració contínua publica també l'executable de Linux i hi passa `test` (perft i signatura del bench), per comprovar el binari que es distribueix.
- README: l'exemple de `SyzygyPath` tenia caràcters de control en lloc de les barres de les rutes.
- `tools/nnue/pgn_a_dades.py`: converteix els PGN dels matxs al format de `datagen`.

**Resultat.** La cerca i l'avaluació són les de la 0.15.0: `bench 12` fa els mateixos 10.841.872 nodes.

## 0.15.0 — NNUE amb buckets de sortida i etiquetes de les taules

**Problema.** Les anàlisis de les derrotes de la 0.14.2 deien que la xarxa veia les posicions més bones del que eren, sobretot als finals: amb +0,5 a +1,0 d'avaluació en el mig joc amb material igual, la puntuació real era del 47,8 % (menys de la meitat), i amb +1 a +2, del 53,7 %. A les dades d'entrenament hi havia una causa clara: el resultat d'una partida de `datagen` és l'etiqueta de totes les seves posicions, també de finals de 6 peces o menys que el motor va jugar malament o que es van adjudicar.

**Canvi.**

- **8 buckets de sortida segons el nombre de peces** (reis inclosos): `bucket = (peces - 2) / 4`, de 0 a 7 (la fórmula de `MaterialCount::<8>` de bullet). La capa de sortida té un joc de pesos per bucket; la capa oculta és la mateixa (768 → 256 ×2). `Nnue.cs` detecta el format per la mida del fitxer (401.984 bytes amb 8 buckets) i continua llegint xarxes sense buckets; `Eval.cs` tria el bucket.
- **Etiquetes exactes per a les posicions de 6 peces o menys.** Nova comanda `ilerda tbrelabel entrada sortida "ruta/3-4-5;ruta/6" fils`: per a cada posició de `datagen` ("FEN | puntuació | resultat") amb 6 peces o menys, substitueix el resultat de la partida pel WDL de Syzygy (les victòries "maleïdes" per la regla dels 50 compten com a taules). La puntuació no es toca. Sobre `mix2.txt` (109,2 M de línies): 10,7 M de posicions amb taula (9,8 %) i **1,86 M de resultats canviats** (0,81 M a victòria blanca, 0,83 M a victòria negra, 0,21 M a taules), en 2,1 minuts.
- **Xarxa nova** entrenada amb `mix2-tb.txt` i el mateix calendari que l'anterior (256 neurones, 20 superbatches, StepLR, WDL 0,75), a una T4 de Kaggle en uns 6 minuts. Incrustada a `src/Ilerda/nets/ilerda-256.bin`.
- Quadern `tools/nnue/ilerda-train-buckets.ipynb` corregit: el fitxer d'exemple de bullet s'escriu sobre `examples/progression/2_output_buckets.rs` (cargo només troba els exemples ja registrats).
- `bench 12` fa 10.841.872 nodes (amb la xarxa antiga, 11.149.241) i la velocitat és d'uns 1,95 M de nodes per segon, igual que abans.

**Resultat.** 5.000 partides contra la 0.14.2 (xarxa antiga; mateix executable, 5+0,05, 6 simultànies, sense taules): +1885 =1844 −1271, 56,1 %, **+42,9 ± 7,7 Elo** (LOS 100 %). A les primeres 504 partides era +53; va baixar fins a +33 a les 2.222 i es va quedar entre +41 i +43.

Les 1.271 derrotes de la xarxa nova acaben totes en mat excepte 2 per temps; amb 5 peces o menys només 344 (950 de les 1.885 de la xarxa antiga) i 556 amb 6–8. De les 559 que arriben a 6 peces o menys, 553 ja estaven perdudes en entrar-hi segons les taules: es perd abans, al mig joc. En 351 derrotes la xarxa va arribar a veure +2,0 o més, i en 288 d'elles amb el material igual. Calibratge (primera aparició de cada tram per partida, mig joc amb material igual):

| Avaluació | Xarxa nova | Xarxa antiga |
|---|---|---|
| +0,5 a +1 | 60,2 % | 47,8 % |
| +1 a +2 | 64,2 % | 53,7 % |
| +2 a +3 | 72,5 % | 64,7 % |
| +3 o més | 82,1 % | 76,0 % |

La xarxa nova també és 43 Elo més forta, i això explica una part de la millora de la taula: no se separen del tot el calibratge i la força. Continua una mica optimista als trams alts.

**Contra altres motors.** Torneig de 5.003 partides, 10+0,1, 16 MB de hash, un fil i sense taules, contra cinc motors externs de la llista [CCRL 40/15](https://www.computerchess.org.uk/ccrl/4040/) (revisada el 7 de novembre de 2026) amb Elo entre 2866 i 3240 (uns 1.000 partides amb cadascun). Amb l'Elo de la llista com a referència de cada rival, la mitjana ponderada surt a **≈3011 ± 9 Elo**, i les cinc estimacions queden entre 2988 i 3049, sense cap tendència segons la força del rival. És una xifra en l'escala de la CCRL però amb el nostre maquinari i control de temps, no un Elo oficial; la 0.14.2 deu quedar uns 40 Elo per sota.

## 0.14.2 — Extensions singulars

**Problema.** Quan la jugada de la taula de transposició és molt millor que totes les altres, la cerca li dedica la mateixa profunditat que a qualsevol jugada. Les jugades forçades (una sola resposta bona) es veuen massa tard.

**Canvi.**

- **Extensió singular.** En un node amb profunditat ≥ `SingDepth` (8) la jugada de la taula, si la seva entrada és de cota inferior o exacta i d'almenys `profunditat - 3`, es verifica: es cerca la mateixa posició **sense ella**, a profunditat `(profunditat - 1) / 2` i amb finestra nul·la al voltant de `puntuació de la taula - profunditat * SingMargin / 16` (marge 32, és a dir, 2 cp per nivell). Si totes les altres jugades queden per sota, la jugada de la taula és *singular* i s'allarga un nivell.
- **Multi-cut.** Si, fins i tot sense la jugada de la taula, es supera beta, el node es talla amb aquella cota.
- La cerca de verificació usa una jugada exclosa per ply: no consulta ni guarda a la taula de transposició, no aprèn la correcció d'avaluació i, si no queda cap jugada legal, retorna fallada baixa.
- Opcions UCI `SingDepth` (8; 1000 la desactiva) i `SingMargin` (32). Amb `SingDepth 1000`, `bench 12` fa 6.818.151 nodes, igual que la 0.14.1; amb el valor per defecte en fa 11.149.241 (+64 % per arribar a la mateixa profunditat, com passa amb les extensions).

**Resultat.** 5.000 partides contra la 0.14.1 (5+0,05, 6 simultànies, sense taules): +1410 =2518 −1072, 53,4 %, **+23,5 ± 6,8 Elo** (LOS 100 %). Durant el match va fluctuar entre +29 (2.143 partides) i +25 (4.416). Com sempre en autojoc, el guany contra un adversari extern serà menor.

Contra Stockfish limitat (200 partides per nivell, 10+0,1, sense taules):

| Stockfish | 0.13.7 | 0.14.2 |
|---|---|---|
| 2600 | 91,2 % (saturat) | 86,2 % (+168 =9 -23, ≈2919, gairebé saturat) |
| 3000 | 38,0 % (≈2915) | 39,2 % (+39 =79 -82, ≈2924) |
| 3190 | 21,2 % (≈2962) | 22,8 % (+13 =65 -122, ≈2978) |

Mitjana dels dos nivells fiables: ≈2951 (≈2938 la 0.13.7), uns +8 Elo, dins del marge de ±40 de cada nivell. Les 227 derrotes: 119 (52 %) acaben amb 8 peces o menys, en 166 (73 %) Ilerda va arribar a veure +1,0 o més i en 112 (49 %) +2,0 o més; cap jugada a profunditat 64. De les 93 derrotes que arriben a 6 peces o menys, en les 93 la posició ja estava perduda en entrar-hi segons les taules, i de les 103 taules que hi arriben cap era una victòria teòrica: les taules no haurien canviat aquest resultat.

## 0.14.1 — Syzygy DTZ a l'arrel

**Problema.** La 0.14.0 sap el resultat de les posicions de fins a 6 peces, però no sap com avançar: en un final guanyat tria entre jugades que mantenen la victòria sense apropar-se a la conversió, i la partida acaba en taules per la regla dels 50 o per repetició.

**Canvi.**

- **Lector DTZ** (`.rtbz`), port del `tbprobe.c` de Fathom: capçalera, mapes de valors (`dtzMap`, 8 i 16 bits), bandera de bàndol i `ProbeDtz`, que dona el DTZ de qualsevol posició (amb la resolució de captures i de captures al pas del WDL). Validat amb `oracle.py`: **0 diferències de DTZ en 30.500 posicions** de 3 a 6 peces (les mateixes del WDL).
- **Jugades de l'arrel filtrades** (`Syzygy.RootMoves`): cada jugada legal rep un rang segons el WDL/DTZ de la posició resultant i la regla dels 50. Es queden només les de millor rang: amb victòria, la de DTZ mínim; amb derrota, la que resisteix més; amb taules, les que no perden. Si en queda una, es juga sense cercar. Si manquen els fitxers DTZ, es fa servir el WDL.
- Opció UCI `SyzygyRoot` (1 per defecte; 0 desactiva el filtre i deixa la 0.14.0).
- Sense `SyzygyPath` el comportament és idèntic: `bench 12` fa 6.818.151 nodes.
- Eines: `tools/syzygy/conversio.py` (autojoc des de posicions guanyades) i `tools/syzygy/finals-guanyats.epd` (1.386 finals guanyats per al bàndol que juga, de 3 a 6 peces, amb DTZ entre 10 i 100).

**Resultat.** Les partides normals gairebé no arriben a finals de 6 peces o menys, així que s'ha mesurat des de `finals-guanyats.epd` (2.000 partides, 10+0,1, 6 simultànies, cada posició amb els colors canviats) contra la 0.14.0, totes dues amb taules: +1000 =606 −394, **+108,7 ± 13,0 Elo** (LOS 100 %). Qui porta el bàndol guanyador:

| Bàndol guanyador | Converteix | Taules | Perd |
|---|---|---|---|
| 0.14.1 (DTZ) | 1000 de 1000 | 0 | 0 |
| 0.14.0 (només WDL) | 394 de 1000 | 606 (260 per la regla dels 50, 57 per repetició) | 0 |

És la mesura de la conversió dels finals guanyats, no de la força general: a les partides normals l'efecte només es veu quan s'arriba a un final de 6 peces o menys. No s'ha repetit el match de 5.000 partides normals.

## 0.14.0 — Taules Syzygy (WDL)

**Problema.** Als finals amb poques peces Ilerda depèn de l'avaluació de la xarxa i de la cerca, i es perd sobretot allà (contra Stockfish, 141 de 252 derrotes acaben amb 8 peces o menys). Les taules Syzygy donen el resultat exacte de totes les posicions de fins a 6 peces.

**Canvi.**

- Nou lector de taules `.rtbw` (WDL), port a C# del `tbprobe.c` de [Fathom](https://github.com/jdart1/Fathom) (MIT; vegeu `THIRD-PARTY-NOTICES.md`): clau de material, codificació d'índexs, descompressió per parells, fitxers mapats a memòria i inicialització tardana de cada taula amb bloqueig. Les constants estan generades per `tools/syzygy/gen_taules.py` (`SyzygyTables.cs`).
- Opcions UCI: `SyzygyPath` (carpetes separades per `;`), `SyzygyProbeDepth` (1 per defecte) i `SyzygyProbeLimit` (7 per defecte, limitat pel màxim de peces de les taules trobades).
- A `Negamax`, si no hi ha enroc, el comptador de 50 jugades és 0 i hi ha prou poques peces, la posició retorna la puntuació de la taula: victòria `+(20000 - ply)`, derrota `-(20000 - ply)`, taules 0 (sota el llindar de mat). Les victòries i derrotes "maleïdes" (per la regla dels 50) compten com a taules.
- Ordres de diagnòstic `tbprobe` i `tbcheck <fitxer>`. Sense `SyzygyPath` el comportament és idèntic: `bench 12` fa 6.818.151 nodes, igual que la 0.13.7.
- Encara no hi ha DTZ: a l'arrel no es filtren jugades, així que en un final guanyat el motor pot no avançar cap a la conversió. Això és la 0.14.1.

**Validació.** `tools/syzygy/oracle.py` genera posicions aleatòries amb python-chess (GPL-3, usat només com a programa extern) i s'hi compara el WDL: **0 diferències en 30.500 posicions** de 3 a 6 peces.

**Resultat.** 5.000 partides contra la 0.13.7 amb les taules activades (5+0,05, 6 simultànies): +1204 =2581 -1215, **-0,8 ± 6,7 Elo** (LOS 41,2 %). Empat tècnic, com s'esperava: el WDL sol no ensenya a convertir un final guanyat, només evita errors a la cerca. Stockfish limitat no usa taules, així que no s'hi ha tornat a calibrar.

## 0.13.7 — Correcció de l'avaluació estàtica per estructura de peons

**Problema.** Analitzant les derrotes contra Stockfish, Ilerda avalua més optimista que ell, i més a mesura que queden menys peces (de +0,9 peons amb 25-32 peces a +2,6 o més amb 8 o menys). La xarxa és petita (768 → 256 → 1) i la cerca confiava en la seva avaluació sense cap correcció.

**Canvi.**

- **Taula de correcció** per bàndol i per estructura de peons (hash dels peons de les dues bandes, 16.384 entrades). Cada entrada és una mitjana mòbil de `puntuació de la cerca - avaluació de la xarxa` (màxim ±100 cp, pes `min(profunditat + 1, 16)/256`). L'avaluació estàtica que usen la poda per marge, el null move i la futilitat és `avaluació + correcció`.
- Només s'aprèn en nodes sense escac, sense puntuacions de mat, quan la millor jugada no és una captura i la cota és coherent amb el signe de l'error.
- A la taula de transposició es guarda l'avaluació **sense** corregir, perquè no es corregeixi dues vegades. Les taules són per fil i es buiden a `ucinewgame`.
- Opció UCI `CorrWeight` (100 per defecte; 0 la desactiva i la cerca queda idèntica a la 0.13.6).
- `bench 12` (un fil): 6.818.151 nodes (abans 6.990.007), uns 2,01 M nodes per segon. Amb `CorrWeight` 0: 6.990.007 nodes, com la 0.13.6.

**Resultat.** 5.000 partides contra la 0.13.6 (5+0,05, 6 simultànies): +1292 =2509 −1199, 50,9 %, **+6,5 ± 6,8 Elo** (LOS 96,9 %). Guany petit però positiu; contra Stockfish limitat (200 partides per nivell, 10+0,1):

| Stockfish | 0.13.6 | 0.13.7 |
|---|---|---|
| 3000 | −119 (≈2881) | −85 (≈2915) |
| 3190 | −261 (≈2930) | −228 (≈2962) |

Contra 2600 fa 177-12-11 (91 %), massa a prop del límit per fiar-se'n. Uns +30 Elo a l'escala de Stockfish, dins del marge de ±40 de cada nivell però en la mateixa direcció en tots.

## 0.13.6 — Triple repetició per a les posicions anteriors a l'arrel

**Problema.** Analitzant les 255 derrotes contra Stockfish de la 0.13.3, en 613 jugades d'Ilerda la cerca arribava a profunditat 64 en 4 ms amb avaluació 0,00, sense ser jugades forçades. Reproduït: a una posició d'una partida perduda (rei sol contra torre, alfil i peó) la cerca donava 0,00 amb l'historial de la partida i -19 peons des de zero. `IsRepetition` donava per taules qualsevol posició ja vista una vegada, també anterior a l'arrel; així que, quan el bàndol perdent movia el rei i tornava a una posició de la partida, la cerca puntuava aquella jugada 0 a l'instant, sense mirar què feia l'adversari, que no està obligat a repetir.

**Canvi.**

- Nova `Position.IsRepetition(ply)`: una posició ja vista **dins de l'arbre de cerca** (arrel inclosa) compta com a taules a la primera repetició; una de la partida **anterior a l'arrel** només si ja s'havia vist dues vegades (triple repetició), com fan els motors forts.
- `DataGen` conserva la funció antiga, perquè la generació de dades no canviï.
- `bench 12` (un fil): 6.990.007 nodes, igual que la 0.13.5: des de zero no hi ha historial, així que la cerca no canvia. A la posició de l'exemple, de 0,00 a -22,9 peons.

**Resultat.** L'autojoc no hi serveix: les dues versions comparteixen la mateixa manera de mirar l'historial, i el defecte només es veu contra un adversari que no repeteix. Contra Stockfish limitat (10+0,1, 200 partides per nivell): 84,5 % al 2600, 33,5 % al 3000 i 18,2 % al 3190, unes **2.900** de mitjana, igual que la 0.13.5 (≈2.903) dins del marge. Les jugades amb profunditat 64 en 4 ms (el símptoma) baixen de 785 a 327 en 600 partides, però les partides perdudes es queden igual (251 contra 252): és una correcció de comportament que no mou la puntuació mesurable. La resta de les 327 són finals tablejats o repeticions dins de l'arbre, que continuen sent taules legítimes.

## 0.13.5 — Reducció iterativa interna i taula de transposició a la quiescència

**Problema.** Quan una posició no tenia jugada a la taula, la cerca la tractava igual que les altres encara que l'ordenació fos dolenta. I la quiescència no consultava la taula: tornava a avaluar i a recórrer captures de posicions ja vistes.

**Canvi.**

- **IIR (*internal iterative reduction*):** a profunditat 4 o més, si la taula no dona cap jugada, es cerca un nivell menys; la iteració següent ja la trobarà. Opció UCI `IirDepth` (4 per defecte; 1000 la desactiva).
- **Quiescència amb taula de transposició:** fora de PV una entrada de qualsevol profunditat talla la cerca; l'avaluació estàtica guardada s'usa en lloc de recalcular-la; els resultats es guarden amb profunditat 0 i la millor captura, que també s'usa per ordenar.
- `bench 12` (un fil): 6.990.007 nodes (abans 9.868.027, -29 %) a uns 2,02 M nodes per segon (abans 2,26 M, -11 %), és a dir, un 21 % menys de temps fins a la mateixa profunditat. Només la taula a la quiescència: 7.968.275 nodes; l'IIR en treu un 12 % més.

**Resultat.** Contra la 0.13.4 (5+0,05, 6 simultànies): +1503 =2179 -1318 en 5.000 partides, **+12,9 ± 7,2 Elo**. Cap partida perduda per temps. **Contra Stockfish limitat** (10+0,1, 200 partides per nivell): 83,8 % al 2600, 34,8 % al 3000 i 18,5 % al 3190, unes **2.900** de mitjana, igual que la 0.13.3 dins del marge: la millora d'autojoc no es veu contra un adversari extern.

## 0.13.4 — Taula de transposició amb buckets, edat i avaluació estàtica

**Problema.** La taula tenia una sola entrada per posició: una col·lisió n'esborrava l'anterior, les entrades de cerques velles ocupaven lloc per sempre (sense edat) i no es guardava l'avaluació estàtica, de manera que `Eval.Evaluate` es calculava a cada node encara que la posició ja s'hagués vist.

**Canvi.**

- **Buckets de 4 entrades** (64 bytes). Una posició pot anar a qualsevol de les 4; el reemplaç tria la lliure o la de menys valor.
- **Edat** de 5 bits, que puja a cada cerca (`go`). El valor d'una entrada és `profunditat - 8 × cerques d'antiguitat`: les velles es reemplacen abans.
- **Avaluació estàtica** (16 bits) a cada entrada; Negamax la reutilitza i només crida `Eval.Evaluate` si no hi és (mai en escac).
- La jugada es guarda en 16 bits (des de, a, promoció) i l'indicador (enroc, al pas) es recupera en comparar amb les jugades generades.
- Mateix esquema sense bloquejos per a Lazy SMP (`Check = clau ^ Data`). No hi ha opcions UCI noves.
- `bench 12` (un fil): 9.868.027 nodes (abans 8.996.114) i uns 2,31 M nodes per segon (abans 2,23 M). Amb `Hash` d'1 MB: 9,91 M nodes contra 11,45 M de la 0.13.3, així que els buckets ajuden quan la taula s'omple.

**Resultat.** Contra la 0.13.3 (5+0,05, 6 simultànies): +1172 =1897 -1133 en 4.202 partides, **+3,2 ± 7,8 Elo**. És un canvi neutre en força: no perd, però tampoc es pot distingir d'un empat. Es fusiona perquè és la base de les singular extensions i de reutilitzar l'avaluació a la quiescència, i perquè ajuda quan la taula s'omple (`Hash` petit o partides llargues). El match es va aturar a 4.202 de les 5.000 previstes; el marge ja és suficient per descartar una regressió. Limitació coneguda: els buckets no estan alineats a 64 bytes, així que un bucket pot ocupar dues línies de cache.

## 0.13.3 — Pila d'acumuladors NNUE i actualització en una sola passada

**Problema.** Cada `MakeMove` actualitzava els acumuladors de la NNUE peça a peça (`Add`/`Remove`, de 2 a 4 passades per jugada, cadascuna sobre les dues perspectives) i cada `UnmakeMove` havia de desfer-ho. A més, les jugades il·legals (que deixen el rei en escac) també tocaven l'acumulador abans de ser descartades.

**Canvi.**

- `Position` guarda una **pila d'acumuladors**, una entrada per jugada feta. `UnmakeMove` només baixa el punter i no recalcula res.
- Nova `Nnue.ApplyDelta`: calcula l'acumulador nou a partir de l'anterior en una sola passada vectoritzada, `dst = src + pesos(afegides) - pesos(tretes)`, amb tres casos (jugada tranquil·la, captura, enroc).
- Les jugades il·legals es descarten abans de tocar l'acumulador.
- `bench 12` (un fil): 8.996.114 nodes, igual que la 0.13.2: la cerca no canvia, només la velocitat.
- **Velocitat:** de 1,57 M a 2,35 M nodes per segon (+50 %), un fil.
- Comprovat que l'avaluació incremental coincideix amb la recalculada des de zero, incloent-hi enroc, captura al pas i promoció amb captura.

**Resultat.** Contra la 0.13.2 (5+0,05, 6 simultànies, banc `tools/obertures.epd`): +1415 =1179 -426 en 3.020 partides, **+118,1 ± 9,8 Elo**. Els dos motors gasten el mateix temps per jugada (112 ms) i la 0.13.3 arriba 0,9 plies més lluny (11,50 contra 10,60). El match es va aturar a 3.020 partides: el marge ja era suficient.

Contra Stockfish limitat (10+0,1, 200 partides per nivell): 86,0 % contra el 2600, 35,2 % contra el 3000 i 17,2 % contra el 3190, unes 2.910 en aquesta escala (la 0.13.2, unes 2.870).

## 0.13.2 — Gestió del temps amb temps òptim i límit dur

**Problema.** Fins a la 0.13.1 el motor tenia un sol límit per jugada (`temps restant / 30 + 3/4 de l'increment`) i el gastava gairebé sempre sencer: cada iteració de l'aprofundiment iteratiu costa 2-3 cops l'anterior, així que la darrera es tallava a mitges i aquell temps es perdia. A més, gastava el mateix temps en una jugada evident que en una de difícil.

**Canvi.**

- Dos temps per jugada: un **temps òptim** (`temps restant / TmDiv + 3/4 de l'increment`) i un **límit dur** (`TmHard` % de l'òptim, mai més d'un terç del temps que queda).
- Passat el temps òptim no s'inicia cap iteració nova. L'òptim s'escala segons l'**estabilitat de la millor jugada**: ×2,0 si acaba de canviar, ×1,4, ×1,1, ×0,9 i ×0,8 si fa 4 iteracions o més que és la mateixa. Si la puntuació cau respecte de la iteració anterior, es multiplica fins a ×1,5 (caiguda de 100 cp o més).
- El límit dur continua aturant la cerca a mitja iteració, només en les jugades difícils.
- Opcions UCI noves: `Tm` (1; 0 = gestió antiga), `TmDiv` (50) i `TmHard` (500).
- `bench 12` (un fil): 8.996.114 nodes, igual que la 0.13.1: la cerca no canvia, només el repartiment del rellotge.

**Afinament** (1.000 partides per configuració contra la 0.13.1, 5+0,05, banc `tools/obertures.epd`): `TmDiv` 25/35/50/70 amb límit 3× donen +43, +79, +87 i +70 Elo (amb 25 es perden 2 partides per temps); amb límit 5×, `TmDiv` 40 dona +106 i `TmDiv` 50 +122; amb límit 8×, +121. Es tria 50 i 5× (marges d'uns ±17 Elo).

**Resultat.** Contra la 0.13.1 (5+0,05, 6 simultànies): +1965 =1603 -660 en 4.228 partides, **+110,9 ± 8,4 Elo**, cap partida perduda per temps. El motor gasta de mitjana 113 ms per jugada (la 0.13.1, 104) i arriba 0,17 plies més lluny. El match es va aturar a 4.228 de les 5.000 previstes; el marge ja és petit.

## 0.13.1 — Taules per material insuficient

**Problema.** Revisant 5.000 partides d'autojoc, 455 de les 2.139 taules acabaven per material insuficient, i en 347 d'aquestes un dels dos motors havia vist +3 peons o més. La xarxa dona puntuacions altes a finals que són taules teòriques: rei i alfil contra rei donava +269 cp a profunditat 8.

**Canvi.**

- Nova `Position.InsufficientMaterial()`: només reis, un sol cavall o alfil, o només alfils de totes dues bandes a caselles del mateix color.
- La cerca (`Negamax`, fora de l'arrel) i la quiescència hi retornen 0. Ara rei i alfil contra rei puntua 0.
- `bench 12` (un fil): 8.996.114 nodes (abans 8.990.810).

**Resultat.** Contra la 0.13.0 (5+0,05, 6 simultànies): +785 =1088 -783 en 2.656 partides, **+0,3 ± 10,2 Elo**. Estava previst: és una correcció d'una avaluació falsa, no una millora de força contra la versió anterior. El match es va aturar a 2.656 de les 5.000 previstes; el marge és suficient per descartar una regressió.

## 0.13.0 — Malus de history amb gravity

**Problema.** La history només tenia bonus (`depth²`) amb un topall lineal: les jugades tranquil·les que es provaven abans de la que talla no en sortien penalitzades.

**Canvi.**

- Quan una jugada tranquil·la talla, rep un bonus de `depth²` (màxim 1500) i les tranquil·les provades abans a aquell node, que no han tallat, reben el mateix valor en negatiu (fins a 64 per node).
- *Gravity*: `h += bonus - h·|bonus| / 6000`, de manera que el valor queda acotat sense retallar-lo a mà.
- `bench 12` (un fil): 8.990.810 nodes (abans 9.115.129).

**Resultat.** Contra la 0.12.0 (5+0,05, 5.000 partides, 6 simultànies): +1490 =2139 -1371, **+8,3 ± 7,3 Elo**, LOS 98,7 %. Cap partida perduda per temps. És una millora petita: la history anterior ja funcionava bé.

## 0.12.0 — PVS i finestres d'aspiració

**Problema.** Quan una jugada no es redueix amb LMR, es cercava amb finestra completa, i cada iteració començava amb finestra infinita.

**Canvi.**

- **PVS:** la primera jugada legal es cerca amb finestra completa; les altres amb finestra nul·la (reduïda si toca LMR) i només es repeteixen amb finestra completa si superen alfa en un node PV.
- **Finestres d'aspiració:** des de profunditat 5 el fil principal cerca amb la finestra [puntuació ± 20] i la dobla cada cop que falla. Els fils ajudants continuen amb finestra completa.
- **Comanda `bench [profunditat]`:** cerca de profunditat fixa (12 per defecte) sobre 10 posicions; el total de nodes (9.115.129 a profunditat 12 amb un fil) identifica la versió.
- **`MoveOverhead`** per defecte passa de 0 a 20 ms, per no perdre per temps amb interfícies gràfiques i xarxa.

**Resultat.** Contra la 0.11.0 (5+0,05, 277 partides vàlides, 6 partides simultànies): +122 =100 -55, uns **+86 Elo** (marge d'uns ±40; no és un SPRT concloent).

## 0.11.0 — Xarxa NNUE reentrenada amb dades noves

**Problema.** La xarxa de la 0.10.0 s'havia entrenat amb etiquetes d'un motor de la 0.6.1 i obertures aleatòries.

**Canvi.**

- Nova xarxa incrustada (`ilerda-256.bin`, mateixa arquitectura 768 → 256 → 1), entrenada a Kaggle amb les 50 M de posicions velles més 22 M de noves: `datagen` amb la 0.10.0 (8.000 nodes) i el llibre propi `llibre.epd`, ajuntades, deduplicades i barrejades amb `tools/merge_shuffle.py`.
- Les dades noves soles empitjoren la xarxa (uns −140 Elo): falta diversitat. Només barrejades amb les velles milloren.

**Resultat.** Contra la 0.10.0: uns +171 Elo. Contra Stockfish limitat (10+0,1, 200 partides per cel·la), la xarxa nova puntua 88,2 % (vella 81,8 %) a `UCI_Elo` 2200, 70,0 % (vella 51,0 %) a 2600 i 17,0 % (vella 12,0 %) a 3000.

**Eines.** `tools/comparar-sf.ps1` (dues xarxes contra Stockfish), `tools/merge_shuffle.py` i `tools/nnue/ilerda-train.ipynb` (notebook de Kaggle).


## 0.10.0 — Avaluació NNUE

**Problema.** L'avaluació eren les taules de posició PeSTO, escrites a mà i sense entendre res de la relació entre les peces.

**Canvi.**

- Nova avaluació NNUE (`Nnue.cs`): xarxa 768 → 256 (×2 perspectives) → 1 amb SCReLU. Les característiques són (peça, casella) vistes des de cada bàndol, així que els acumuladors s'actualitzen sumant i restant a cada peça afegida o treta (`AddPiece`/`RemovePiece`) i desfer una jugada els restaura sol. L'avaluació final és vectoritzada (`Vector<short>`).
- La xarxa va **dins de l'executable** (`src/Ilerda/nets/ilerda-256.bin`, 395 KB, recurs incrustat) i es carrega en arrencar. Opció UCI `EvalFile`: buida = xarxa incrustada, `none` = tornar a PeSTO, o la ruta d'un altre fitxer `quantised.bin` de bullet.
- Entrenada a Kaggle (GPU T4, bullet, 4,5 min) amb 50 M de posicions de `datagen` de la 0.6.1 (5.000 nodes, obertures aleatòries), deduplicades. Vegeu `tools/nnue/kaggle-bullet.md`.
- Ordre `eval` per veure l'avaluació d'una posició.

**Resultat.** Contra la 0.9.1 (10+0,1, 200 partides, un fil): +131 =31 -38, **+175 ± 49 Elo**, LOS 100 %. A 5+0,05 contra el mateix executable amb PeSTO: +135 =26 -39, +182 ± 51 Elo. La cerca va uns 1,7 cops més lenta que amb PeSTO (≈2,2 M contra ≈3,9 M nodes per segon), i tot i això guanya amb claredat.

**Eines.** `tools/subset` (extreu un subconjunt de les dades al format de bullet), `tools/ajustar.ps1` amb `-Contra` (jugar contra una altra versió) i noms de registre vàlids.


## 0.9.1 — Magic bitboards

**Problema.** Els atacs de torres, alfils i dames es calculaven amb rajos casella a casella, i era una part notable del temps de cada node.

**Canvi.**

- `Attacks.Bishop`/`Rook` fan servir magic bitboards (`(occ & màscara) * màgic >> desplaçament` indexa una taula d'atacs). Els números màgics es busquen en arrencar amb una llavor fixa; el motor respon en uns 0,1 s.
- La cerca no canvia: mateixos nodes que la 0.9.0 (4.485.351 a profunditat 12 des de la posició inicial), 26 OK a `ilerda test`.

**Resultat.** Uns 4,2 M → 4,9 M nodes per segon (+18 %) a un fil. Contra la 0.9.0 (10+0,1, 100 partides): +33 =40 -27, +21 ± 53 Elo, LOS 78,1 %. És una optimització de velocitat pura, així que s'adopta sense exigir el LOS del 95 %, que amb 100 partides no es pot assolir.

## 0.9.0 — Cerca multifil (Lazy SMP)

**Problema.** El motor només feia servir un nucli, i en tornejos de mòduls es compta amb tots els de la màquina.

**Canvi.**

- Opció UCI `Threads` (1 per defecte): fils ajudants que cerquen la mateixa posició amb la taula de transposició compartida. El fil principal porta el temps i tria la jugada; els ajudants se salten alguns nivells d'aprofundiment per no repetir feina.
- La taula de transposició és ara sense bloquejos: cada entrada són dues paraules de 64 bits (dades i `clau ^ dades`) i una entrada escrita a mitges es descarta com a no trobada.
- Opcions `MoveOverhead` (0 ms per defecte) i `SoftTime` (100 = desactivat). El límit dur de temps no passa d'un terç del temps que queda.
- UCI: el `stop` que arribava just després d'un `go` ja no es perd, i els valors no numèrics de `go` s'ignoren en lloc de fer caure el motor.

**Resultat.** Amb 1 fil la cerca és idèntica a la 0.7.0 (mateixos nodes a profunditat 12) i contra ella fa +39 =29 -32, +24 ± 58 Elo (LOS 79,7 %, 10+0,1, 100 partides): soroll. `Threads=4` contra `Threads=1` (5+0,05, 200 partides): +102 =58 -40, +111 Elo. `SoftTime=60`: +5 Elo, soroll i no s'activa. Per a tornejos cal posar `Threads` al nombre de nuclis.

## 0.7.0 — Reverse futility i futility

**Problema.** A poca profunditat la cerca encara explorava jugades en posicions ja decidides pel material o la posició.

**Canvi.**

- *Reverse futility*: a profunditat 6 o menys, si l'avaluació estàtica supera beta amb un marge de 90 cp per nivell, es talla la branca. No en línia principal, en escac ni quan es busquen mats.
- *Futility*: a profunditat 4 o menys, una jugada tranquil·la que no dona escac i amb l'avaluació 110 cp per nivell per sota d'alfa es salta. La primera jugada legal es cerca sempre.
- Els marges són opcions UCI (`RfpMargin`, `FutMargin`) per afinar-los amb `tools/ajustar.ps1`; encara no s'han afinat.

**Resultat.** Contra la v0.6.1 (10+0,1, 100 partides, SPRT 0/10): +40 =41 -19, +74 ± 53 Elo, LOS 99,7 %. L'SPRT no va concloure, però el signe és molt clar.

**Eina nova: `datagen`.** `ilerda datagen <partides> <nodes> <fitxer> [fils] [llavor] [llibre.epd]` fa partides d'autojoc amb límit de nodes i escriu `FEN | puntuació (blanques) | resultat` de les posicions tranquil·les, per a Texel i NNUE. Obertures aleatòries o d'un llibre EPD, i adjudicació de partides decidides. `Searcher` té ara `NodeLimit` i `LastScore`.

## 0.6.1 — LMR (Late Move Reductions)

**Problema.** La cerca dedicava la mateixa profunditat a les jugades tranquil·les que es proven tard (ja ordenades per la taula de transposició, les captures, els killers i l'history), que gairebé mai són la millor.

**Canvi.**

- Les jugades tranquil·les a partir de la cinquena es cerquen a profunditat reduïda amb finestra nul·la, i si superen alfa es tornen a cercar a fons. No es redueixen les captures, les promocions, els escacs, els killers, res en escac ni a l'arrel.
- La reducció és `0,75 + ln(profunditat) · ln(jugada) / 2,25`, menys 1 cada 2500 punts d'*history*, i mai fa que la profunditat baixi de 1.
- Els tres paràmetres són opcions UCI (`LmrDiv`, `LmrStart`, `LmrHist`) per poder-ne provar variants sense recompilar, amb `tools/ajustar.ps1`.

**Resultat.** Contra la v0.5.0 (10+0,1, 100 partides, SPRT 0/10): +47 =30 -23, +85 ± 59 Elo, LOS 99,8 %. L'SPRT no va concloure, però el signe és molt clar. Una primera versió, que reduïa des de la quarta jugada i sense tenir en compte l'*history*, només va fer +35 ± 58 Elo i no es va publicar.

**Afinament.** Sis variants dels paràmetres, 200 partides cadascuna (5+0,05): cap queda fora del soroll (de -2 a +19 Elo, marge ±40). No s'adopta cap canvi. Vegeu el README.

## 0.5.0 — Poda null move

**Problema.** La cerca explorava totes les jugades de posicions on el bàndol ja està tan bé que no hi ha res a temer.

**Canvi.**

- `Position.MakeNullMove`/`UnmakeNullMove` passen el torn sense moure i mantenen la clau Zobrist.
- A `Negamax`, si el bàndol té peces, no està en escac i l'avaluació ja supera beta, es cerca amb el torn passat i profunditat reduïda (`R = 2 + profunditat/6`). Si encara supera beta, es poda la branca.
- No s'aplica en escac, a l'arrel, sense peces (perill de zugzwang), dues vegades seguides ni quan es busquen mats.
- `ilerda test` comprova també les claus després d'un null move.

**Resultat.** Contra la v0.4.0 (10+0,1, 100 partides, SPRT 0/10): +48 =25 -27, +74 ± 60 Elo, LOS 99,2 %. L'SPRT no va concloure, però la millora és molt probable.

**Referència externa.** Contra Stockfish amb `UCI_Elo` limitat (10+0,1, 40 partides per nivell, versió 0.4.0): 84 % al 1800, 63 % al 2100, 50 % al 2400 i 19 % al 2700, és a dir, al voltant de 2400 en aquest test. És una referència orientativa: el ritme és molt ràpid i l'escala de Stockfish no és la de CCRL.

## 0.4.0 — Killers i history

**Problema.** Les jugades que no capturen res es provaven en l'ordre en què es generaven. L'alfa-beta talla molt més quan les millors jugades surten primer.

**Canvi.**

- *Killers*: es recorden dues jugades tranquil·les per nivell de la cerca que han tallat una línia, i es proven abans que la resta.
- *History*: cada jugada tranquil·la que talla suma punts (per bàndol, casella d'origen i de destí, amb límit); les que en tenen més es proven primer. S'envelleix (es divideix per 2) abans de cada cerca.
- Ordre final: jugada de la taula de transposició, captures (MVV-LVA), promocions, killers i history.

**Resultat.** A la posició inicial arriba a profunditat 8 en ~1 s (la 0.3.0 en trigava 5,5). Contra la v0.3.0 (10+0,1, 100 partides, SPRT 0/10): +43 =28 -29, +49 ± 59 Elo, LOS 95 %. L'SPRT no va concloure, així que la millora és probable però no confirmada.

**Eines noves.** `tools/calibrar.ps1` estima l'Elo d'una versió jugant contra Stockfish amb `UCI_Elo` limitat.

## 0.3.0 — Taula de transposició i repeticions

**Problema.** La v0.2 no detectava repeticions i tornava a cercar les mateixes posicions per camins diferents, així que només arribava a profunditat 6–9.

**Canvi.**

- `Position` manté una clau Zobrist incremental (peces, bàndol, drets d'enroc i columna d'en passant) i un historial de claus de la partida.
- Les posicions ja vistes des de l'últim peó o captura es valoren com a taules, també les anteriors a l'arrel de la cerca.
- Nova `TranspositionTable` (64 MB per defecte, opció UCI `Hash`): talls per límit exacte, inferior i superior, i la millor jugada guardada es prova primer. Les puntuacions de mat es guarden relatives a la posició.
- `ilerda test` comprova també que la clau incremental coincideix amb la recalculada.

**Resultat.** Contra la v0.2 (10+0,1, 95 partides, SPRT 0/10): +61 =28 -6, +230 ± 65 Elo. H1 acceptada.

## 0.2.0 — Avaluació amb taules de posició

**Problema.** La v0.1 només comptava material i donava 5 cp per cada fila que avançava un peó, sigui quin sigui.
En una partida contra Stockfish es va veure: jugava 3.a4 i 7.h4 sense sentit, i no entenia que anava perdent
(Stockfish veia +6 mentre Ilerda creia estar a -1).

**Canvi.** `Eval.cs` fa servir l'avaluació *tapered* de PeSTO (Ronald Friederich, Chess Programming Wiki):

- Cada peça té un valor segons la casella, una taula per al mig joc i una altra per al final.
- La *fase de la partida* (segons les peces que queden) barreja les dues puntuacions.
- Així el rei vol estar enrocat al mig joc i al centre en el final, els cavalls al centre, els peons avancen per la columna que toca, etc.

**Eines noves.** `tools/match.ps1` compara dues versions amb `cutechess-cli` i un test SPRT, i
`tools/openings.pgn` té 20 obertures curtes perquè les partides no es repeteixin.
