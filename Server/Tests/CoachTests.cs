using System;
using System.Collections.Generic;
using System.Diagnostics;
using QuoridorAI;

namespace QuoridorTests
{
    static class CoachTests
    {
        public static void Run(TestLog log)
        {
            Opening(log);
            MissedWin(log);
            LetWin(log);
            SelfBlock(log);
            RandomGames(log);
            CoachSelfPlay(log);
        }

        static BoardSnapshot Snap(QuoridorBoard b, List<WallInfo> walls)
        {
            BoardSnapshot s = new BoardSnapshot();
            s.p1x = b.pawnX[0]; s.p1y = b.pawnY[0]; s.p2x = b.pawnX[1]; s.p2y = b.pawnY[1];
            s.p1Walls = b.wallsLeft[0]; s.p2Walls = b.wallsLeft[1];
            s.walls = new List<WallInfo>(walls);
            return s;
        }

        // Build a log the same way the game does: one board summary per finished turn.
        public static ReplayData Record(IList<int> actions, string mode, int firstPlayer = 1)
        {
            QuoridorBoard b = new QuoridorBoard();
            List<WallInfo> walls = new List<WallInfo>();
            ReplayData data = new ReplayData { gameId = "test", mode = mode, firstPlayer = firstPlayer };
            data.initialBoard = Snap(b, walls);

            int player = firstPlayer;
            foreach (int a in actions)
            {
                if (!b.Apply(player - 1, a)) throw new Exception("illegal action in test game: " + a);
                bool wall = !QuoridorBoard.IsPawnAction(a);
                if (wall)
                {
                    QuoridorBoard.DecodeWall(a, out bool h, out int wx, out int wy);
                    walls.Add(new WallInfo { horizontal = h, x = QuoridorBoard.WallIndexToWorld(wx), z = QuoridorBoard.WallIndexToWorld(wy) });
                }
                ReplayTurn t = new ReplayTurn();
                t.turn = data.turns.Count + 1;
                t.player = player;
                t.type = wall ? ReplayTurn.WallPlace : ReplayTurn.PawnMove;
                t.board = Snap(b, walls);
                data.turns.Add(t);
                if (b.Winner() >= 0) { data.finished = true; break; }
                player = 3 - player;
            }
            return data;
        }

        static void Opening(TestLog log)
        {
            QuoridorBoard b = new QuoridorBoard();
            CoachDecision forward = CoachEngine.ReviewDecision(b, 1, 0);
            log.Check("opening: forward is best", forward != null && forward.isBest && forward.Verdict == CoachVerdict.Best,
                forward == null ? "null" : forward.justification);

            CoachDecision side = CoachEngine.ReviewDecision(b, 1, 2);
            log.Check("opening: sideways loses a tempo", side != null && !side.isBest && side.loss >= 0.9f && side.Tag == CoachTag.SlowMove,
                side == null ? "null" : side.loss + " " + side.justification);

            CoachDecision p2 = CoachEngine.ReviewDecision(b, 2, 1);
            log.Check("opening: player 2 forward (south) is best", p2 != null && p2.isBest && p2.takenLabel.Contains("앞"), p2 == null ? "null" : p2.takenLabel);

            CoachDecision wall = CoachEngine.ReviewDecision(b, 1, QuoridorBoard.EncodeWall(true, 0, 0));
            log.Check("opening: pointless wall is not best", wall != null && !wall.isBest && wall.loss > 0.5f, wall == null ? "null" : wall.loss.ToString());
        }

        static void MissedWin(TestLog log)
        {
            QuoridorBoard b = new QuoridorBoard();
            b.SetPawn(0, 4, 7);
            b.SetPawn(1, 0, 4);
            CoachDecision d = CoachEngine.ReviewDecision(b, 1, 2); // east instead of north (win)
            log.Check("missed win is a blunder", d != null && d.Verdict == CoachVerdict.Blunder && d.Tag == CoachTag.MissedWin, d == null ? "null" : d.justification);
            CoachDecision w = CoachEngine.ReviewDecision(b, 1, 0);
            log.Check("winning move is best", w != null && w.isBest && w.valueTaken >= CoachEngine.WinValue - 1, w == null ? "null" : w.reasoning);
        }

        static void LetWin(TestLog log)
        {
            QuoridorBoard b = new QuoridorBoard();
            b.SetPawn(0, 4, 3);
            b.SetPawn(1, 4, 1); // one step from row 0
            CoachDecision d = CoachEngine.ReviewDecision(b, 1, 0);
            log.Check("letting the opponent arrive is a blunder", d != null && d.Verdict == CoachVerdict.Blunder && d.Tag == CoachTag.LetWin, d == null ? "null" : d.justification);

            // the only saving moves are walls under the opponent
            CoachDecision best = CoachEngine.ReviewDecision(b, 1, d.bestAction);
            log.Check("blocking wall is best", best != null && best.isBest && !QuoridorBoard.IsPawnAction(best.action), best == null ? "null" : best.takenLabel);
        }

        static void SelfBlock(TestLog log)
        {
            QuoridorBoard b = new QuoridorBoard();
            b.SetPawn(1, 0, 8); // the opponent comes down the far left, so the wall below only hurts me
            // a wall directly in front of my own pawn
            CoachDecision d = CoachEngine.ReviewDecision(b, 1, QuoridorBoard.EncodeWall(true, 4, 0));
            log.Check("wall in front of myself is tagged", d != null && d.Tag == CoachTag.SelfBlock, d == null ? "null" : d.Tag + " " + d.loss + " my " + d.myBefore + ">" + d.myAfter + " opp " + d.oppBefore + ">" + d.oppAfter);
        }

        static void RandomGames(TestLog log)
        {
            Random rng = new Random(12345);
            bool[] legal = new bool[QuoridorBoard.ActionCount];
            int decisions = 0, games = 12;
            bool ok = true;
            string detail = "";
            Stopwatch sw = Stopwatch.StartNew();

            for (int g = 0; g < games && ok; g++)
            {
                QuoridorBoard b = new QuoridorBoard();
                List<int> actions = new List<int>();
                int player = 0;
                while (b.Winner() < 0 && actions.Count < 80)
                {
                    b.GetLegalActions(player, legal);
                    int a;
                    if (rng.NextDouble() < 0.7) a = b.GetGreedyPawnAction(player);
                    else
                    {
                        List<int> pool = new List<int>();
                        for (int i = 0; i < legal.Length; i++) if (legal[i]) pool.Add(i);
                        a = pool[rng.Next(pool.Count)];
                    }
                    b.Apply(player, a);
                    actions.Add(a);
                    player = 1 - player;
                }

                ReplayData data = Record(actions, "PVP");
                CoachGameReview review = CoachEngine.ReviewGame(data);
                if (review.decisions.Count != data.turns.Count) { ok = false; detail = "decisions " + review.decisions.Count + " != turns " + data.turns.Count; }
                for (int i = 0; i < review.decisions.Count && ok; i++)
                {
                    CoachDecision d = review.decisions[i];
                    if (d.action != actions[d.turnIndex]) { ok = false; detail = "derived action differs at turn " + d.turnNumber; }
                    if (d.loss < 0 || float.IsNaN(d.loss) || d.accuracy < 0 || d.accuracy > 100.001f) { ok = false; detail = "bad loss/accuracy at turn " + d.turnNumber; }
                    if (string.IsNullOrEmpty(d.justification) || string.IsNullOrEmpty(d.situation)) { ok = false; detail = "empty text at turn " + d.turnNumber; }
                }
                decisions += review.decisions.Count;

                CoachReport report = CoachEngine.BuildReport(review.ForPlayer(1));
                int counted = 0;
                foreach (int c in report.verdictCounts) counted += c;
                if (counted != report.decisions) { ok = false; detail = "verdict counts do not add up"; }
            }
            sw.Stop();
            double perDecision = sw.Elapsed.TotalMilliseconds / Math.Max(1, decisions);
            log.Check("random games review cleanly", ok, detail + " (" + decisions + " decisions, " + perDecision.ToString("0.0") + " ms each)");
            log.Check("review is fast enough (< 250 ms per move)", perDecision < 250, perDecision.ToString("0.0") + " ms");

            // PVE reviews only the human, ONLINE only the local seat
            ReplayData pve = Record(new[] { 0, 1, 0, 1 }, "PVE");
            log.Check("PVE reviews Player 1 only", CoachEngine.ReviewGame(pve).decisions.TrueForAll(d => d.player == 1) && CoachEngine.ReviewGame(pve).decisions.Count == 2, "");
            ReplayData online = Record(new[] { 0, 1, 0, 1 }, "ONLINE");
            online.localPlayer = 2;
            log.Check("ONLINE reviews the local seat only", CoachEngine.ReviewGame(online).decisions.TrueForAll(d => d.player == 2) && CoachEngine.ReviewGame(online).decisions.Count == 2, "");
        }

        // Both sides play the coach's best move: the game must finish, and every move must be judged best.
        static void CoachSelfPlay(TestLog log)
        {
            QuoridorBoard b = new QuoridorBoard();
            List<int> actions = new List<int>();
            int player = 0;
            while (b.Winner() < 0 && actions.Count < 200)
            {
                List<CoachOption> options = CoachEngine.Evaluate(b, player);
                int a = options[0].action;
                b.Apply(player, a);
                actions.Add(a);
                player = 1 - player;
            }
            log.Check("coach self-play finishes", b.Winner() >= 0, actions.Count + " plies");

            CoachGameReview review = CoachEngine.ReviewGame(Record(actions, "PVP"));
            bool allBest = review.decisions.TrueForAll(d => d.isBest);
            CoachReport report = CoachEngine.BuildReport(review.decisions);
            log.Check("coach's own moves are all best", allBest && report.avgAccuracy > 99.9f, "accuracy " + report.avgAccuracy);
        }
    }
}
