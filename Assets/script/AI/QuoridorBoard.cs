using System.Collections.Generic;

namespace QuoridorAI
{
    // =========================================================
    // 쿼리도 순수 게임 로직 (UnityEngine/물리 없음)
    // 강화학습 학습 환경과 실제 게임의 AI 판단에 같이 사용한다.
    //
    // 좌표계
    //  - 칸 (x, y): x = 열 0..8, y = 행 0..8
    //    월드 좌표: worldX = -48 + 12 * x, worldZ = -48 + 12 * y
    //  - 플레이어 0 (= 게임의 Player 1): y = 0 에서 시작, y = 8 도달 시 승리
    //  - 플레이어 1 (= 게임의 Player 2 / AI): y = 8 에서 시작, y = 0 도달 시 승리
    //  - 벽 중심은 칸 사이 교차점 (wx, wy) 0..7
    //    월드 좌표: worldX = -42 + 12 * wx, worldZ = -42 + 12 * wy
    //    가로벽(horizontal): 행 wy 와 wy+1 사이를 막는다 (열 wx, wx+1)
    //    세로벽(vertical)  : 열 wx 와 wx+1 사이를 막는다 (행 wy, wy+1)
    //
    // 행동(action) 번호 (총 140개)
    //  0~3   : 한 칸 이동  N(+y), S(-y), E(+x), W(-x)
    //  4~7   : 상대 말 직선 점프 N, S, E, W
    //  8~11  : 대각선 점프 NE, NW, SE, SW
    //  12~75 : 가로벽 (12 + wy * 8 + wx)
    //  76~139: 세로벽 (76 + wy * 8 + wx)
    //
    // 강화학습 에이전트는 "항상 자기가 아래(y=0)에서 위로 올라간다"는 정규화(canonical) 시점으로 본다.
    // 플레이어 1은 보드를 180도 돌려서 보며, 행동 번호도 같은 방식으로 변환한다.
    // =========================================================
    public class QuoridorBoard
    {
        public const int Size = 9;
        public const int WallGrid = 8;
        public const int MaxWalls = 10;

        public const int PawnActions = 12;
        public const int WallActionsPerOrientation = WallGrid * WallGrid; // 64
        public const int HorizontalWallOffset = PawnActions;                                   // 12
        public const int VerticalWallOffset = PawnActions + WallActionsPerOrientation;         // 76
        public const int ActionCount = PawnActions + WallActionsPerOrientation * 2;            // 140

        // 관측값 크기: 내 위치(81) + 상대 위치(81) + 가로벽(64) + 세로벽(64)
        //            + 막힌 세로이동 칸경계(9*8) + 막힌 가로이동 칸경계(8*9) + 남은 벽/최단거리(4)
        //            + 말 이동별 거리 변화(12) + 벽별 상대 거리 증가(64*2) + 벽별 내 거리 증가(64*2)
        // 뒤의 세 가지는 "이 수를 두면 최단 거리가 어떻게 바뀌는지"를 미리 계산해 준 값이다.
        // 이것이 없으면 신경망이 미로에서 길을 못 찾고 제자리를 맴돌거나, 효과 없는 벽을 놓는다.
        public const int BaseObservationSize = Size * Size * 2 + WallActionsPerOrientation * 2 + Size * WallGrid * 2 + 4; // 438
        public const int ObservationSize = BaseObservationSize + PawnActions + WallActionsPerOrientation * 4;            // 706

        const int MaxWallGainFeature = 8; // 벽 하나로 늘어나는 거리를 이 값으로 나눠 0~1 로 만든다

        public const int NoPath = 999;

        static readonly int[] DX = { 0, 0, 1, -1 };
        static readonly int[] DY = { 1, -1, 0, 0 };

        // 180도 회전 시 이동 방향 행동 번호 변환표
        static readonly int[] PawnActionFlip = { 1, 0, 3, 2, 5, 4, 7, 6, 11, 10, 9, 8 };

        public readonly int[] pawnX = new int[2];
        public readonly int[] pawnY = new int[2];
        public readonly int[] wallsLeft = new int[2];

        public readonly bool[,] hWall = new bool[WallGrid, WallGrid];
        public readonly bool[,] vWall = new bool[WallGrid, WallGrid];

        // hBlock[x, y]: (x, y) <-> (x, y+1) 이동이 막힘 (x 0..8, y 0..7)
        public readonly bool[,] hBlock = new bool[Size, WallGrid];
        // vBlock[x, y]: (x, y) <-> (x+1, y) 이동이 막힘 (x 0..7, y 0..8)
        public readonly bool[,] vBlock = new bool[WallGrid, Size];

        // BFS 재사용 버퍼
        readonly int[] bfsQueue = new int[Size * Size];
        readonly int[] bfsDist = new int[Size * Size];

        public QuoridorBoard()
        {
            Reset();
        }

        public void Reset(int wallsPerPlayer = MaxWalls)
        {
            ClearWalls();
            pawnX[0] = 4; pawnY[0] = 0;
            pawnX[1] = 4; pawnY[1] = Size - 1;
            wallsLeft[0] = wallsPerPlayer;
            wallsLeft[1] = wallsPerPlayer;
        }

        public void ClearWalls()
        {
            System.Array.Clear(hWall, 0, hWall.Length);
            System.Array.Clear(vWall, 0, vWall.Length);
            System.Array.Clear(hBlock, 0, hBlock.Length);
            System.Array.Clear(vBlock, 0, vBlock.Length);
        }

        public void SetPawn(int player, int x, int y)
        {
            pawnX[player] = Clamp(x, 0, Size - 1);
            pawnY[player] = Clamp(y, 0, Size - 1);
        }

        public static int GoalRow(int player) { return player == 0 ? Size - 1 : 0; }

        // 승자 (없으면 -1)
        public int Winner()
        {
            if (pawnY[0] == GoalRow(0)) return 0;
            if (pawnY[1] == GoalRow(1)) return 1;
            return -1;
        }

        // ---------------------------------------------------------
        // 이동 가능 여부
        // ---------------------------------------------------------
        public bool CanStep(int x, int y, int dir)
        {
            switch (dir)
            {
                case 0: return y + 1 < Size && !hBlock[x, y];       // N
                case 1: return y - 1 >= 0 && !hBlock[x, y - 1];    // S
                case 2: return x + 1 < Size && !vBlock[x, y];       // E
                case 3: return x - 1 >= 0 && !vBlock[x - 1, y];    // W
            }
            return false;
        }

        public struct PawnMove
        {
            public int action;
            public int x;
            public int y;
        }

        // 표준 쿼리도 규칙에 따른 말 이동 목록 (실제 좌표/실제 행동 번호)
        public void GetPawnMoves(int player, List<PawnMove> result)
        {
            result.Clear();
            int mx = pawnX[player], my = pawnY[player];
            int ox = pawnX[1 - player], oy = pawnY[1 - player];

            for (int d = 0; d < 4; d++)
            {
                if (!CanStep(mx, my, d)) continue;
                int nx = mx + DX[d], ny = my + DY[d];

                if (nx != ox || ny != oy)
                {
                    result.Add(new PawnMove { action = d, x = nx, y = ny });
                    continue;
                }

                // 바로 앞에 상대가 있음 → 직선 점프, 막혀 있으면 대각선
                if (CanStep(ox, oy, d))
                {
                    result.Add(new PawnMove { action = 4 + d, x = ox + DX[d], y = oy + DY[d] });
                }
                else
                {
                    int p0 = d < 2 ? 2 : 0; // 수직 이동이면 동/서, 수평 이동이면 북/남
                    for (int p = p0; p < p0 + 2; p++)
                    {
                        if (!CanStep(ox, oy, p)) continue;
                        int tx = ox + DX[p], ty = oy + DY[p];
                        int diag = DiagonalAction(tx - mx, ty - my);
                        if (diag < 0) continue;
                        bool exists = false;
                        foreach (var m in result) if (m.action == diag) { exists = true; break; }
                        if (!exists) result.Add(new PawnMove { action = diag, x = tx, y = ty });
                    }
                }
            }
        }

        static int DiagonalAction(int dx, int dy)
        {
            if (dx == 1 && dy == 1) return 8;   // NE
            if (dx == -1 && dy == 1) return 9;  // NW
            if (dx == 1 && dy == -1) return 10; // SE
            if (dx == -1 && dy == -1) return 11; // SW
            return -1;
        }

        readonly List<PawnMove> moveBuffer = new List<PawnMove>(8);

        public bool TryGetPawnTarget(int player, int action, out int tx, out int ty)
        {
            GetPawnMoves(player, moveBuffer);
            foreach (var m in moveBuffer)
            {
                if (m.action == action) { tx = m.x; ty = m.y; return true; }
            }
            tx = ty = -1;
            return false;
        }

        // ---------------------------------------------------------
        // 벽
        // ---------------------------------------------------------
        public static bool IsPawnAction(int action) { return action >= 0 && action < PawnActions; }

        public static void DecodeWall(int action, out bool horizontal, out int wx, out int wy)
        {
            horizontal = action < VerticalWallOffset;
            int idx = action - (horizontal ? HorizontalWallOffset : VerticalWallOffset);
            wx = idx % WallGrid;
            wy = idx / WallGrid;
        }

        public static int EncodeWall(bool horizontal, int wx, int wy)
        {
            return (horizontal ? HorizontalWallOffset : VerticalWallOffset) + wy * WallGrid + wx;
        }

        // 벽 겹침/교차 검사 (경로 검사는 제외)
        public bool IsWallSpotFree(bool horizontal, int wx, int wy)
        {
            if (wx < 0 || wx >= WallGrid || wy < 0 || wy >= WallGrid) return false;
            if (hWall[wx, wy] || vWall[wx, wy]) return false; // 같은 자리 or 십자 교차

            if (horizontal)
            {
                if (wx > 0 && hWall[wx - 1, wy]) return false;
                if (wx < WallGrid - 1 && hWall[wx + 1, wy]) return false;
                if (hBlock[wx, wy] || hBlock[wx + 1, wy]) return false;
            }
            else
            {
                if (wy > 0 && vWall[wx, wy - 1]) return false;
                if (wy < WallGrid - 1 && vWall[wx, wy + 1]) return false;
                if (vBlock[wx, wy] || vBlock[wx, wy + 1]) return false;
            }
            return true;
        }

        public bool IsWallLegal(int player, bool horizontal, int wx, int wy)
        {
            if (wallsLeft[player] <= 0) return false;
            if (!IsWallSpotFree(horizontal, wx, wy)) return false;

            // 임시로 놓고 두 플레이어 모두 길이 남는지 확인
            SetWallEdges(horizontal, wx, wy, true);
            bool ok = HasPath(0) && HasPath(1);
            SetWallEdges(horizontal, wx, wy, false);
            return ok;
        }

        void SetWallEdges(bool horizontal, int wx, int wy, bool value)
        {
            if (horizontal)
            {
                hBlock[wx, wy] = value;
                hBlock[wx + 1, wy] = value;
            }
            else
            {
                vBlock[wx, wy] = value;
                vBlock[wx, wy + 1] = value;
            }
        }

        // 검사 없이 벽 추가 (씬에서 읽어올 때 사용). 보드 밖으로 삐져나온 벽도 보드 안쪽 부분만 반영한다.
        public void AddWallUnchecked(bool horizontal, int wx, int wy)
        {
            if (wx >= 0 && wx < WallGrid && wy >= 0 && wy < WallGrid)
            {
                if (horizontal) hWall[wx, wy] = true; else vWall[wx, wy] = true;
            }

            if (horizontal)
            {
                if (wy < 0 || wy >= WallGrid) return;
                for (int x = wx; x <= wx + 1; x++)
                    if (x >= 0 && x < Size) hBlock[x, wy] = true;
            }
            else
            {
                if (wx < 0 || wx >= WallGrid) return;
                for (int y = wy; y <= wy + 1; y++)
                    if (y >= 0 && y < Size) vBlock[wx, y] = true;
            }
        }

        // ---------------------------------------------------------
        // 최단 거리 (BFS, 말은 장애물로 보지 않음)
        // ---------------------------------------------------------
        public int ShortestPath(int player)
        {
            return ShortestPathFrom(pawnX[player], pawnY[player], GoalRow(player));
        }

        public bool HasPath(int player)
        {
            return ShortestPath(player) < NoPath;
        }

        public int ShortestPathFrom(int sx, int sy, int goalRow)
        {
            if (sy == goalRow) return 0;

            for (int i = 0; i < bfsDist.Length; i++) bfsDist[i] = -1;
            int head = 0, tail = 0;
            int start = sy * Size + sx;
            bfsQueue[tail++] = start;
            bfsDist[start] = 0;

            while (head < tail)
            {
                int cur = bfsQueue[head++];
                int cx = cur % Size, cy = cur / Size;
                for (int d = 0; d < 4; d++)
                {
                    if (!CanStep(cx, cy, d)) continue;
                    int nx = cx + DX[d], ny = cy + DY[d];
                    int n = ny * Size + nx;
                    if (bfsDist[n] >= 0) continue;
                    bfsDist[n] = bfsDist[cur] + 1;
                    if (ny == goalRow) return bfsDist[n];
                    bfsQueue[tail++] = n;
                }
            }
            return NoPath;
        }

        // ---------------------------------------------------------
        // 합법 행동 / 적용
        // ---------------------------------------------------------

        // legal[action] = true 이면 둘 수 있는 수 (실제 행동 번호 기준). 합법 수 개수를 반환한다.
        public int GetLegalActions(int player, bool[] legal)
        {
            System.Array.Clear(legal, 0, legal.Length);
            int count = 0;

            GetPawnMoves(player, moveBuffer);
            foreach (var m in moveBuffer)
            {
                legal[m.action] = true;
                count++;
            }

            if (wallsLeft[player] > 0)
            {
                for (int wy = 0; wy < WallGrid; wy++)
                {
                    for (int wx = 0; wx < WallGrid; wx++)
                    {
                        if (IsWallLegal(player, true, wx, wy)) { legal[EncodeWall(true, wx, wy)] = true; count++; }
                        if (IsWallLegal(player, false, wx, wy)) { legal[EncodeWall(false, wx, wy)] = true; count++; }
                    }
                }
            }
            return count;
        }

        // 행동 적용. 불가능한 수면 false (아무것도 바뀌지 않음)
        public bool Apply(int player, int action)
        {
            if (IsPawnAction(action))
            {
                if (!TryGetPawnTarget(player, action, out int tx, out int ty)) return false;
                pawnX[player] = tx;
                pawnY[player] = ty;
                return true;
            }

            if (action < 0 || action >= ActionCount) return false;
            DecodeWall(action, out bool horizontal, out int wx, out int wy);
            if (!IsWallLegal(player, horizontal, wx, wy)) return false;

            if (horizontal) hWall[wx, wy] = true; else vWall[wx, wy] = true;
            SetWallEdges(horizontal, wx, wy, true);
            wallsLeft[player]--;
            return true;
        }

        // 검사 없이 벽을 놓고 / 되돌린다 (탐색에서 수를 둬 보고 무르는 용도).
        // 놓기 전에 IsWallSpotFree 와 경로 검사를 호출한 쪽에서 끝내야 한다.
        public void PlaceWallRaw(int player, bool horizontal, int wx, int wy)
        {
            if (horizontal) hWall[wx, wy] = true; else vWall[wx, wy] = true;
            SetWallEdges(horizontal, wx, wy, true);
            wallsLeft[player]--;
        }

        public void RemoveWallRaw(int player, bool horizontal, int wx, int wy)
        {
            if (horizontal) hWall[wx, wy] = false; else vWall[wx, wy] = false;
            SetWallEdges(horizontal, wx, wy, false);
            wallsLeft[player]++;
        }

        // 최단 경로를 가장 많이 줄이는 말 이동 (휴리스틱/대체 수). 없으면 -1
        public int GetGreedyPawnAction(int player)
        {
            GetPawnMoves(player, moveBuffer);
            int best = -1, bestDist = int.MaxValue;
            int goal = GoalRow(player);
            foreach (var m in moveBuffer)
            {
                int d = ShortestPathFrom(m.x, m.y, goal);
                if (d < bestDist) { bestDist = d; best = m.action; }
            }
            return best;
        }

        // ---------------------------------------------------------
        // 정규화(canonical) 시점 변환: 플레이어 1은 보드를 180도 회전해서 본다
        // 같은 변환을 두 번 하면 원래대로 돌아오므로 실제→정규, 정규→실제 모두 이 함수를 쓴다.
        // ---------------------------------------------------------
        // 상대 경로를 가장 많이 늘리는 벽 (학습용 규칙 기반 상대가 사용).
        // gain = (상대 거리 증가량) - (내 거리 증가량). 놓을 벽이 없으면 -1
        public int GetBestBlockingWallAction(int player, out int gain)
        {
            gain = 0;
            int best = -1;
            if (wallsLeft[player] <= 0) return best;

            int opp = 1 - player;
            int myDist = ShortestPath(player);
            int oppDist = ShortestPath(opp);

            for (int o = 0; o < 2; o++)
            {
                bool horizontal = o == 0;
                for (int wy = 0; wy < WallGrid; wy++)
                {
                    for (int wx = 0; wx < WallGrid; wx++)
                    {
                        if (!IsWallLegal(player, horizontal, wx, wy)) continue;

                        SetWallEdges(horizontal, wx, wy, true);
                        int g = (ShortestPath(opp) - oppDist) - (ShortestPath(player) - myDist);
                        SetWallEdges(horizontal, wx, wy, false);

                        if (g > gain) { gain = g; best = EncodeWall(horizontal, wx, wy); }
                    }
                }
            }
            return best;
        }

        public static int CanonicalAction(int action, int player)
        {
            if (player == 0 || action < 0) return action;
            if (IsPawnAction(action)) return PawnActionFlip[action];

            DecodeWall(action, out bool horizontal, out int wx, out int wy);
            return EncodeWall(horizontal, WallGrid - 1 - wx, WallGrid - 1 - wy);
        }

        // 정규화 시점의 관측값을 buf 에 기록한다 (길이 ObservationSize)
        public void WriteObservation(int player, float[] buf)
        {
            System.Array.Clear(buf, 0, buf.Length);
            bool flip = player == 1;
            int opp = 1 - player;
            int o = 0;

            // 내 위치, 상대 위치 (one-hot)
            buf[o + CellIndex(pawnX[player], pawnY[player], flip)] = 1f; o += Size * Size;
            buf[o + CellIndex(pawnX[opp], pawnY[opp], flip)] = 1f; o += Size * Size;

            // 벽 중심
            for (int wy = 0; wy < WallGrid; wy++)
            {
                for (int wx = 0; wx < WallGrid; wx++)
                {
                    int cx = flip ? WallGrid - 1 - wx : wx;
                    int cy = flip ? WallGrid - 1 - wy : wy;
                    if (hWall[wx, wy]) buf[o + cy * WallGrid + cx] = 1f;
                    if (vWall[wx, wy]) buf[o + WallActionsPerOrientation + cy * WallGrid + cx] = 1f;
                }
            }
            o += WallActionsPerOrientation * 2;

            // 막힌 칸 경계 (hBlock: 9x8)
            for (int y = 0; y < WallGrid; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (!hBlock[x, y]) continue;
                    int cx = flip ? Size - 1 - x : x;
                    int cy = flip ? WallGrid - 1 - y : y;
                    buf[o + cy * Size + cx] = 1f;
                }
            }
            o += Size * WallGrid;

            // 막힌 칸 경계 (vBlock: 8x9)
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < WallGrid; x++)
                {
                    if (!vBlock[x, y]) continue;
                    int cx = flip ? WallGrid - 1 - x : x;
                    int cy = flip ? Size - 1 - y : y;
                    buf[o + cy * WallGrid + cx] = 1f;
                }
            }
            o += Size * WallGrid;

            // 남은 벽 수, 최단 거리
            buf[o++] = wallsLeft[player] / (float)MaxWalls;
            buf[o++] = wallsLeft[opp] / (float)MaxWalls;
            int myDist = ShortestPath(player);
            int oppDist = ShortestPath(opp);
            buf[o++] = System.Math.Min(myDist, 40) / 40f;
            buf[o++] = System.Math.Min(oppDist, 40) / 40f;

            // 말 이동별 거리 변화 (정규화 행동 번호 순서). 둘 수 없는 이동은 0,
            // 한 칸 가까워지면 0.75, 그대로면 0.5, 멀어지면 0.25 (점프로 두 칸 줄면 1)
            int goal = GoalRow(player);
            GetPawnMoves(player, moveBuffer);
            foreach (var m in moveBuffer)
            {
                int d = ShortestPathFrom(m.x, m.y, goal);
                float v = 0.5f + 0.25f * (myDist - d);
                buf[o + CanonicalAction(m.action, player)] = v < 0.05f ? 0.05f : (v > 1f ? 1f : v);
            }
            o += PawnActions;

            // 벽별 효과: 그 벽을 놓으면 상대 / 내 최단 거리가 몇 칸 늘어나는지 (놓을 수 없는 벽은 0)
            // 순서: 상대-가로(64), 상대-세로(64), 나-가로(64), 나-세로(64)
            if (wallsLeft[player] > 0)
            {
                for (int ori = 0; ori < 2; ori++)
                {
                    bool horizontal = ori == 0;
                    for (int wy = 0; wy < WallGrid; wy++)
                    {
                        for (int wx = 0; wx < WallGrid; wx++)
                        {
                            if (!IsWallSpotFree(horizontal, wx, wy)) continue;

                            SetWallEdges(horizontal, wx, wy, true);
                            int dOpp = ShortestPath(opp);
                            int dMe = ShortestPath(player);
                            SetWallEdges(horizontal, wx, wy, false);
                            if (dOpp >= NoPath || dMe >= NoPath) continue; // 길을 완전히 막는 벽은 둘 수 없다

                            int cx = flip ? WallGrid - 1 - wx : wx;
                            int cy = flip ? WallGrid - 1 - wy : wy;
                            int idx = ori * WallActionsPerOrientation + cy * WallGrid + cx;
                            buf[o + idx] = System.Math.Min(dOpp - oppDist, MaxWallGainFeature) / (float)MaxWallGainFeature;
                            buf[o + WallActionsPerOrientation * 2 + idx] = System.Math.Min(dMe - myDist, MaxWallGainFeature) / (float)MaxWallGainFeature;
                        }
                    }
                }
            }
            o += WallActionsPerOrientation * 4;
        }

        static int CellIndex(int x, int y, bool flip)
        {
            if (flip) { x = Size - 1 - x; y = Size - 1 - y; }
            return y * Size + x;
        }

        // ---------------------------------------------------------
        // 월드 좌표 변환 (씬 배치: 칸 간격 12, 보드 중심 0)
        // ---------------------------------------------------------
        public const float CellSpacing = 12f;
        public const float BoardHalf = 48f;

        public static int WorldToCell(float w) { return Clamp((int)System.Math.Round((w + BoardHalf) / CellSpacing), 0, Size - 1); }
        public static float CellToWorld(int c) { return -BoardHalf + CellSpacing * c; }
        public static int WorldToWallIndex(float w) { return (int)System.Math.Round((w + BoardHalf - CellSpacing * 0.5f) / CellSpacing); }
        public static float WallIndexToWorld(int i) { return -BoardHalf + CellSpacing * 0.5f + CellSpacing * i; }

        static int Clamp(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
    }

    // 게임 중 실제로 설치된 벽 목록 (AI가 씬 상태를 읽을 때 사용)
    public static class QuoridorWallRegistry
    {
        static readonly List<UnityEngine.Transform> walls = new List<UnityEngine.Transform>();

        public static void Register(UnityEngine.Transform wall)
        {
            walls.RemoveAll(w => w == null);
            if (wall != null && !walls.Contains(wall)) walls.Add(wall);
        }

        public static List<UnityEngine.Transform> GetWalls()
        {
            walls.RemoveAll(w => w == null); // 씬 재시작으로 파괴된 벽 정리
            return walls;
        }
    }
}
