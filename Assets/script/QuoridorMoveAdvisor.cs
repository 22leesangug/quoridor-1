using QuoridorAI;
using Unity.MLAgents.Policies;
using Unity.Sentis;
using UnityEngine;

// PVE 에서 사람(Player 1)에게 강화학습 모델이 고른 수를 추천한다.
// H 키를 누르면 현재 보드를 Player 1 시점으로 모델에 물어보고, 그 수를 노란색으로 표시만 한다 (실제로 두지는 않음).
// 보드를 바꾸지 않으므로 행동 로그(리플레이)에는 기록하지 않는다.
// GameManager 가 자동으로 붙인다.
public class QuoridorMoveAdvisor : MonoBehaviour, IQuoridorAgentHost
{
    public const KeyCode HintKey = KeyCode.H;

    private const float DecisionTimeout = 3f;  // 이 시간 안에 모델의 답이 오지 않으면 포기
    private const float CellMarkerY = 1.06f;   // 초록 이동 화살표(1.08) 바로 아래
    private const float WallY = 0.5f;          // 실제 벽과 같은 높이
    private static readonly Color HintColor = new Color(1f, 0.85f, 0.1f, 0.9f);

    private QuoridorAgent agent;
    private QuoridorBoard board;       // 추천을 요청한 시점의 보드
    private bool waiting;
    private float waitedSeconds;
    private bool showing;
    private string message = "";

    private GameObject cellMarker;
    private GameObject wallMarker;
    private Mesh discMesh;
    private Material cellMaterial;
    private Material wallMaterial;

    private readonly bool[] legalBuffer = new bool[QuoridorBoard.ActionCount];

    public QuoridorBoard Board { get { return board; } }

    // 추천 표시가 떠 있는가 / 표시 중인 행동 번호 (없으면 -1)
    public bool IsShowing { get { return showing; } }
    public int SuggestedAction { get; private set; } = -1;

    // ---------------------------------------------------------
    // 조건
    // ---------------------------------------------------------
    PlayerMovement Human()
    {
        GameManager gm = GameManager.Instance;
        return (gm != null && gm.player1 != null) ? gm.player1.GetComponent<PlayerMovement>() : null;
    }

    // PVE, 리플레이 아님, 게임 진행 중, 사람(Player 1)의 차례
    bool CanAdvise()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null || ReplaySession.IsReplaying) return false;
        if (gm.gameMode != GameManager.GameMode.PVE) return false;
        if (gm.IsGameEnded || gm.isPaused) return false;
        return gm.currentTurn == GameManager.TurnState.Player1;
    }

    // 추천에는 항상 가장 강한 모델을 쓴다 (AI 가 쓰는 QuoridorRLBrain 에 연결된 모델을 빌려 온다)
    ModelAsset FindModel()
    {
        GameManager gm = GameManager.Instance;
        QuoridorRLBrain brain = (gm != null && gm.player2 != null) ? gm.player2.GetComponent<QuoridorRLBrain>() : null;
        if (brain == null) return null;
        if (brain.hardModel != null) return brain.hardModel;
        if (brain.normalModel != null) return brain.normalModel;
        return brain.beginnerModel;
    }

    // ---------------------------------------------------------
    // 요청 / 응답
    // ---------------------------------------------------------
    void Update()
    {
        if (!CanAdvise())
        {
            // 차례가 넘어가거나 메뉴를 열면 추천을 지운다
            if (waiting || showing || message.Length > 0) Clear();
            return;
        }

        if (Input.GetKeyDown(HintKey))
        {
            if (showing || waiting) Clear();
            else Request();
        }

        if (waiting)
        {
            waitedSeconds += Time.unscaledDeltaTime;
            if (waitedSeconds > DecisionTimeout)
            {
                waiting = false;
                message = "AI 추천을 받지 못했습니다";
            }
        }

        if (showing) Pulse();
    }

    void Request()
    {
        Clear();

        PlayerMovement human = Human();
        ModelAsset model = FindModel();
        if (human == null || model == null)
        {
            message = "추천에 쓸 AI 모델이 없습니다";
            return;
        }

        board = human.BuildBoardSnapshot();

        if (agent == null)
        {
            // Player 1 시점(playerIndex 0), 확률이 가장 높은 수만 고르도록 Deterministic
            agent = QuoridorAgent.Create(null, "Hint_Agent", this, 0, 0, model, BehaviorType.InferenceOnly, true);
        }
        agent.playerIndex = 0;

        waiting = true;
        waitedSeconds = 0f;
        message = "AI가 수를 고르는 중...";
        agent.RequestDecision(); // 다음 Academy 스텝(FixedUpdate)에 OnAgentAction 으로 답이 온다
    }

    public void OnAgentAction(QuoridorAgent from, int realAction)
    {
        if (!waiting) return; // 이미 취소했거나 차례가 넘어간 뒤에 도착한 답
        waiting = false;

        if (!CanAdvise() || board == null)
        {
            Clear();
            return;
        }

        // 모델이 둘 수 없는 수를 골랐다면(둘 수가 하나도 없을 때 등) 최단 경로 이동으로 대체
        int legalCount = board.GetLegalActions(0, legalBuffer);
        int action = realAction;
        if (action < 0 || action >= legalBuffer.Length || !legalBuffer[action]) action = board.GetGreedyPawnAction(0);
        if (legalCount == 0 || action < 0)
        {
            message = "둘 수 있는 수가 없습니다";
            return;
        }

        Show(action);
    }

    // ---------------------------------------------------------
    // 표시
    // ---------------------------------------------------------
    void Show(int action)
    {
        if (QuoridorBoard.IsPawnAction(action))
        {
            int tx, ty;
            if (!board.TryGetPawnTarget(0, action, out tx, out ty))
            {
                message = "AI 추천을 받지 못했습니다";
                return;
            }

            EnsureCellMarker();
            cellMarker.transform.position = new Vector3(QuoridorBoard.CellToWorld(tx), CellMarkerY, QuoridorBoard.CellToWorld(ty));
            cellMarker.SetActive(true);
            message = "AI 추천: 말을 " + DescribeMove(tx - board.pawnX[0], ty - board.pawnY[0]) + " (노란 칸)";
        }
        else
        {
            bool horizontal;
            int wx, wy;
            QuoridorBoard.DecodeWall(action, out horizontal, out wx, out wy);

            if (!EnsureWallMarker())
            {
                message = "AI 추천을 받지 못했습니다";
                return;
            }
            // 위치와 회전은 AI 가 벽을 둘 때(PlayerMovement.ExecuteBoardAction)와 같은 기준
            wallMarker.transform.position = new Vector3(QuoridorBoard.WallIndexToWorld(wx), WallY, QuoridorBoard.WallIndexToWorld(wy));
            wallMarker.transform.rotation = horizontal ? Quaternion.Euler(90, 90, 0) : Quaternion.Euler(90, 0, 0);
            wallMarker.SetActive(true);
            message = "AI 추천: " + (horizontal ? "가로" : "세로") + " 벽 설치 (노란 벽)";
        }

        SuggestedAction = action;
        showing = true;
    }

    // Player 1 기준: +y 가 앞(W), +x 가 오른쪽(D)
    static string DescribeMove(int dx, int dy)
    {
        string forward = dy > 0 ? "앞" : (dy < 0 ? "뒤" : "");
        string side = dx > 0 ? "오른쪽" : (dx < 0 ? "왼쪽" : "");

        if (forward.Length > 0 && side.Length > 0) return forward + "·" + side + " 대각선으로 이동";
        string direction = forward.Length > 0 ? forward : side;
        bool jump = Mathf.Abs(dx) + Mathf.Abs(dy) > 1;
        return direction + "으로 " + (jump ? "점프" : "이동");
    }

    void Clear()
    {
        waiting = false;
        showing = false;
        SuggestedAction = -1;
        message = "";
        if (cellMarker != null) cellMarker.SetActive(false);
        if (wallMarker != null) wallMarker.SetActive(false);
    }

    // 눈에 띄도록 천천히 깜빡인다 (일시정지와 무관하게 실제 시간 기준)
    void Pulse()
    {
        float alpha = Mathf.Lerp(0.45f, 0.95f, (Mathf.Sin(Time.unscaledTime * 5f) + 1f) * 0.5f);
        Color c = HintColor;
        c.a = alpha;
        if (cellMaterial != null) cellMaterial.color = c;
        if (wallMaterial != null) wallMaterial.color = c;
    }

    void EnsureCellMarker()
    {
        if (cellMarker != null) return;

        // 칸 위에 눕힌 원판
        const int segments = 32;
        const float radius = 4.6f;
        Vector3[] vertices = new Vector3[segments + 1];
        int[] triangles = new int[segments * 3];
        vertices[0] = Vector3.zero;
        for (int i = 0; i < segments; i++)
        {
            float angle = Mathf.PI * 2f * i / segments;
            vertices[i + 1] = new Vector3(Mathf.Sin(angle) * radius, 0f, Mathf.Cos(angle) * radius);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % segments + 1;
        }
        discMesh = new Mesh { name = "AI hint disc" };
        discMesh.vertices = vertices;
        discMesh.triangles = triangles;
        discMesh.RecalculateNormals();

        cellMaterial = new Material(Shader.Find("Sprites/Default"));
        cellMaterial.color = HintColor;

        cellMarker = new GameObject("AI hint cell", typeof(MeshFilter), typeof(MeshRenderer));
        cellMarker.GetComponent<MeshFilter>().sharedMesh = discMesh;
        MeshRenderer renderer = cellMarker.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = cellMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        cellMarker.SetActive(false);
    }

    // 사람의 유령 벽을 복제해 노란색으로 칠한다 (모양과 크기가 실제 벽과 같다)
    bool EnsureWallMarker()
    {
        if (wallMarker != null) return true;

        PlayerMovement human = Human();
        if (human == null || human.ghostWall == null) return false;

        wallMarker = Instantiate(human.ghostWall);
        wallMarker.name = "AI hint wall";
        foreach (Collider col in wallMarker.GetComponentsInChildren<Collider>(true)) Destroy(col);

        wallMaterial = (human.blueTransparent != null)
            ? new Material(human.blueTransparent)
            : new Material(Shader.Find("Sprites/Default"));
        wallMaterial.color = HintColor;

        foreach (Renderer r in wallMarker.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = true;
            r.sharedMaterial = wallMaterial;
        }
        wallMarker.SetActive(false);
        return true;
    }

    // ---------------------------------------------------------
    // 안내 문구
    // ---------------------------------------------------------
    void OnGUI()
    {
        if (!CanAdvise()) return;

        GUIStyle style = new GUIStyle(GUI.skin.label);
        style.font = QuoridorUIFont.Get();
        style.fontSize = 21;
        style.fontStyle = FontStyle.Bold;
        style.normal.textColor = showing ? HintColor : Color.white;

        Matrix4x4 oldMatrix = GUI.matrix;
        float scale = Mathf.Min(Screen.height / 1080f, Screen.width / 960f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));

        // Player 1 정보(왼쪽 위) 바로 아래
        string text = message.Length > 0 ? message : "H: AI 추천 보기";
        if (showing) text += "\nH: 추천 숨기기";
        GUI.Label(new Rect(30, 140, 520, 70), text, style);

        GUI.matrix = oldMatrix;
    }

    void OnDestroy()
    {
        if (agent != null) Destroy(agent.gameObject);
        if (cellMarker != null) Destroy(cellMarker);
        if (wallMarker != null) Destroy(wallMarker);
        if (discMesh != null) Destroy(discMesh);
        if (cellMaterial != null) Destroy(cellMaterial);
        if (wallMaterial != null) Destroy(wallMaterial);
    }
}
