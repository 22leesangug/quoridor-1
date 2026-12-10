using System.Collections;
using QuoridorAI;
using Unity.MLAgents.Policies;
using Unity.Sentis;
using UnityEngine;

// PVE 에서 사람(Player 1)에게 강화학습 모델이 고른 수를 추천한다.
// H 키를 누르면 현재 보드를 Player 1 시점으로 모델에 물어보고, 그 수를 노란색으로 표시만 한다 (실제로 두지는 않음).
// 추천 이유는 계산한 사실(최단 거리 변화 등)로 만들고, API 키가 있으면 QuoridorHintLLM 이 문장을 다듬는다.
// F2 키로 API 키 입력 창을 연다 (입력한 키는 이 PC 의 저장 폴더에만 저장).
// 보드를 바꾸지 않으므로 행동 로그(리플레이)에는 기록하지 않는다.
// GameManager 가 자동으로 붙인다.
public class QuoridorMoveAdvisor : MonoBehaviour, IQuoridorAgentHost
{
    public const KeyCode HintKey = KeyCode.H;
    public const KeyCode ApiKeyDialogKey = KeyCode.F2;

    private const float DecisionTimeout = 3f;  // 이 시간 안에 모델의 답이 오지 않으면 포기
    private const float CellMarkerY = 1.06f;   // 초록 이동 화살표(1.08) 바로 아래
    private const float WallY = 0.5f;          // 실제 벽과 같은 높이
    private static readonly Color HintColor = new Color(1f, 0.85f, 0.1f, 0.9f);

    private QuoridorAgent agent;
    private QuoridorBoard board;       // 추천을 요청한 시점의 보드
    private int me;                    // 추천을 요청한 사람 (0 또는 1)
    private bool waiting;
    private float waitedSeconds;
    private bool showing;
    private string message = "";
    private string explanation = "";   // 추천 이유 (템플릿 문장, API 응답이 오면 그 문장으로 교체)
    private bool explaining;           // API 응답을 기다리는 중
    private int requestId;             // 늦게 도착한 응답을 버리기 위한 번호

    // API 키 입력 창
    private bool dialogOpen;
    private string keyInput = "";
    private string urlInput = "";
    private string dialogStatus = "";
    private bool dialogTesting;
    private int dialogTestId;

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
    // 추천을 받는 사람의 번호 (0 = Player 1, 1 = Player 2). 추천을 쓸 수 없는 모드면 -1
    // PVE 는 Player 1, 온라인은 방 설정에서 허용했을 때 내 자리.
    static int Me()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null) return -1;
        if (gm.gameMode == GameManager.GameMode.PVE) return 0;
        if (gm.gameMode == GameManager.GameMode.ONLINE && OnlineSession.InMatch && OnlineSession.AllowHints)
        {
            int seat = OnlineSession.LocalSeat;
            return (seat == 0 || seat == 1) ? seat : -1;
        }
        return -1;
    }

    PlayerMovement Human()
    {
        GameManager gm = GameManager.Instance;
        int me = Me();
        if (gm == null || me < 0) return null;
        Transform obj = (me == 0) ? gm.player1 : gm.player2;
        return (obj != null) ? obj.GetComponent<PlayerMovement>() : null;
    }

    // 리플레이 아님, 게임 진행 중, 추천을 받는 사람의 차례
    bool CanAdvise()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null || ReplaySession.IsReplaying) return false;
        int me = Me();
        if (me < 0) return false;
        if (gm.IsGameEnded || gm.isPaused || gm.inputBlocked) return false;
        return gm.currentTurn == (me == 0 ? GameManager.TurnState.Player1 : GameManager.TurnState.Player2);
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
        if (dialogOpen)
        {
            // ESC: 창만 닫는다 (같은 키로 게임 메뉴가 열리므로 일시정지는 메뉴가 이어받는다)
            if (Input.GetKeyDown(KeyCode.Escape)) dialogOpen = false;
            return;
        }

        if (OnlineMatch.ChatOpen) return; // 채팅을 치는 중에는 H, F2 를 글자로만 받는다

        if (CanConfigure() && Input.GetKeyDown(ApiKeyDialogKey))
        {
            OpenDialog();
            return;
        }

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
        me = Me();

        if (agent == null)
        {
            // 추천을 받는 사람의 시점, 확률이 가장 높은 수만 고르도록 Deterministic
            agent = QuoridorAgent.Create(null, "Hint_Agent", this, me, 0, model, BehaviorType.InferenceOnly, true);
        }
        agent.playerIndex = me;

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
        int legalCount = board.GetLegalActions(me, legalBuffer);
        int action = realAction;
        if (action < 0 || action >= legalBuffer.Length || !legalBuffer[action]) action = board.GetGreedyPawnAction(me);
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
        string actionText;

        if (QuoridorBoard.IsPawnAction(action))
        {
            int tx, ty;
            if (!board.TryGetPawnTarget(me, action, out tx, out ty))
            {
                message = "AI 추천을 받지 못했습니다";
                return;
            }

            EnsureCellMarker();
            cellMarker.transform.position = new Vector3(QuoridorBoard.CellToWorld(tx), CellMarkerY, QuoridorBoard.CellToWorld(ty));
            cellMarker.SetActive(true);
            actionText = "말을 " + DescribeMove((tx - board.pawnX[me]) * (me == 0 ? 1 : -1), (ty - board.pawnY[me]) * (me == 0 ? 1 : -1));
            message = "AI 추천: " + actionText + " (노란 칸)";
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
            PlayerMovement.GroundWall(wallMarker.transform); // 놓인 벽과 같은 높이·바닥으로 맞춘다
            actionText = (horizontal ? "가로" : "세로") + " 벽 설치";
            message = "AI 추천: " + actionText + " (노란 벽)";
        }

        SuggestedAction = action;
        showing = true;
        Explain(action, actionText);
    }

    // 추천 이유: 계산한 사실로 만든 문장을 바로 보여주고, API 키가 있으면 더 자연스러운 설명으로 바꾼다
    void Explain(int action, string actionText)
    {
        PlayerMovement human = Human();
        QuoridorBoard after = (human != null) ? human.BuildBoardSnapshot() : null;
        if (after == null || !after.Apply(me, action)) return;

        QuoridorHintFacts facts = QuoridorHintFacts.Build(board, after, me, action, actionText);
        explanation = facts.TemplateSentence();

        if (!QuoridorHintLLM.HasApiKey) return;

        int id = requestId;
        explaining = true;
        StartCoroutine(QuoridorHintLLM.Explain(facts, text =>
        {
            if (id != requestId) return; // 그 사이에 추천이 지워졌거나 바뀜
            explaining = false;
            if (!string.IsNullOrEmpty(text)) explanation = text; // 실패하면 템플릿 문장을 그대로 둔다
        }));
    }

    // 보는 사람 기준: +y 가 앞(W), +x 가 오른쪽(D). Player 2 는 반대편에서 보므로 부호를 뒤집어 넘긴다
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
        explanation = "";
        explaining = false;
        requestId++;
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
        if (dialogOpen)
        {
            DrawDialog();
            return;
        }
        if (!CanAdvise()) return;

        GUIStyle style = new GUIStyle(GUI.skin.label);
        style.font = QuoridorUIFont.Get();
        style.fontSize = 21;
        style.fontStyle = FontStyle.Bold;
        style.wordWrap = true;
        style.alignment = TextAnchor.UpperLeft;
        style.normal.textColor = showing ? HintColor : Color.white;

        Matrix4x4 oldMatrix = GUI.matrix;
        float scale = Mathf.Min(Screen.height / 1080f, Screen.width / 960f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));

        // Player 1 정보(왼쪽 위) 바로 아래
        string text = message.Length > 0 ? message : "H: AI 추천 보기";
        if (showing && explanation.Length > 0) text += "\n" + explanation + (explaining ? " …" : "");
        if (showing) text += "\nH: 추천 숨기기";
        else if (message.Length == 0)
            text += QuoridorHintLLM.HasApiKey ? "\nF2: API 키 설정" : "\nF2: API 키를 넣으면 AI가 이유를 설명해 줍니다";
        GUI.Label(new Rect(30, 140, 560, 220), text, style);

        GUI.matrix = oldMatrix;
    }

    // ---------------------------------------------------------
    // API 키 입력 창 (F2)
    // ---------------------------------------------------------

    // 추천을 쓸 수 있는 게임이 진행 중이고 다른 메뉴가 열려 있지 않을 때만 연다
    bool CanConfigure()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null || ReplaySession.IsReplaying) return false;
        if (Me() < 0) return false;
        return !gm.IsGameEnded && !gm.isPaused && !gm.inputBlocked;
    }

    void OpenDialog()
    {
        Clear();
        dialogOpen = true;
        keyInput = "";
        urlInput = QuoridorHintLLM.BaseUrl;
        dialogTesting = false;
        dialogStatus = QuoridorHintLLM.HasApiKey
            ? "저장된 키가 있습니다 (" + QuoridorHintLLM.KeySource + "). 새 키를 넣으면 바뀝니다."
            : "키가 없습니다. 위 칸에 붙여 넣으세요 (Ctrl+V).";
        GameManager.Instance.SetPaused(true); // 입력하는 동안 게임과 타이머를 멈춘다
    }

    void CloseDialog()
    {
        dialogOpen = false;
        dialogTestId++;
        if (GameManager.Instance != null) GameManager.Instance.SetPaused(false);
    }

    // 키와 주소를 저장하고, 모델 목록을 받아 온 뒤 실제로 한 번 호출해서 동작하는지 확인한다
    void SaveAndTest()
    {
        string key = keyInput.Trim();
        if (key.Length > 0)
        {
            string error = QuoridorHintLLM.SaveApiKey(key);
            if (error != null)
            {
                dialogStatus = "저장 실패: " + error;
                return;
            }
            keyInput = "";
        }

        if (urlInput.Trim().TrimEnd('/') != QuoridorHintLLM.BaseUrl) QuoridorHintLLM.BaseUrl = urlInput;
        urlInput = QuoridorHintLLM.BaseUrl;

        if (!QuoridorHintLLM.HasApiKey)
        {
            dialogStatus = "키를 입력해 주세요.";
            return;
        }

        StartCoroutine(TestConnection(true));
    }

    IEnumerator TestConnection(bool reloadModels)
    {
        int id = ++dialogTestId;
        dialogTesting = true;

        if (reloadModels || QuoridorHintLLM.AvailableModels.Count == 0)
        {
            dialogStatus = "모델 목록을 받아 오는 중...";
            bool ok = false;
            yield return QuoridorHintLLM.LoadModels(result => ok = result);
            if (id != dialogTestId) yield break;
            if (!ok)
            {
                dialogTesting = false;
                dialogStatus = "연결 실패: " + QuoridorHintLLM.LastError;
                yield break;
            }
        }

        // 예시 상황으로 한 번 요청
        QuoridorHintFacts sample = new QuoridorHintFacts();
        sample.actionText = "말을 앞으로 이동";
        sample.myBefore = 6; sample.myAfter = 5;
        sample.oppBefore = 7; sample.oppAfter = 7;
        sample.myWalls = 10; sample.oppWalls = 9;

        dialogStatus = "연결 확인 중... (모델 " + QuoridorHintLLM.Model + ")";
        string text = null;
        yield return QuoridorHintLLM.Explain(sample, result => text = result);
        if (id != dialogTestId) yield break;

        dialogTesting = false;
        dialogStatus = !string.IsNullOrEmpty(text)
            ? "연결 성공! 이제 H 키를 누르면 AI가 이유를 설명합니다.\n예시 응답: " + text
            : "연결 실패: " + QuoridorHintLLM.LastError;
    }

    void DrawDialog()
    {
        GUI.depth = -20;

        Matrix4x4 oldMatrix = GUI.matrix;
        float scale = Mathf.Min(Screen.height / 1080f, Screen.width / 960f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        float width = Screen.width / scale, height = Screen.height / scale;

        Font font = QuoridorUIFont.Get();
        GUIStyle label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 22, wordWrap = true };
        label.normal.textColor = Color.white;
        GUIStyle title = new GUIStyle(label) { fontSize = 30, fontStyle = FontStyle.Bold };
        GUIStyle small = new GUIStyle(label) { fontSize = 16 };
        small.normal.textColor = new Color(0.75f, 0.75f, 0.75f);
        GUIStyle field = new GUIStyle(GUI.skin.textField) { font = font, fontSize = 22 };
        GUIStyle button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 22 };

        // 화면 전체를 어둡게, 가운데에 창
        Color oldColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.DrawTexture(new Rect(0, 0, width, height), Texture2D.whiteTexture);
        GUI.color = oldColor;

        const float w = 860f, h = 640f;
        Rect box = new Rect((width - w) / 2f, (height - h) / 2f, w, h);
        GUI.Box(box, GUIContent.none);
        GUI.Box(box, GUIContent.none);

        float x = box.x + 30f, y = box.y + 25f, inner = w - 60f;
        GUI.Label(new Rect(x, y, inner, 40), "AI 설명용 API 키 (금오공대 AI)", title);
        y += 50;
        GUI.Label(new Rect(x, y, inner, 70),
            "키를 넣으면 추천 수의 이유를 AI가 문장으로 설명합니다. 키는 이 PC에만 저장되고 게임 파일이나 저장소에는 들어가지 않습니다.", label);
        y += 78;

        // 키 발급 페이지
        if (GUI.Button(new Rect(x, y, 260, 40), "키 발급 페이지 열기", button)) Application.OpenURL(QuoridorHintLLM.KeyPageUrl);
        GUI.Label(new Rect(x + 275, y + 8, inner - 275, 30), "kumohai.kumoh.ac.kr → 개발자 → API 키", small);
        y += 54;

        GUI.Label(new Rect(x, y, 120, 36), "API 키", label);
        GUI.SetNextControlName("ApiKeyField");
        keyInput = GUI.PasswordField(new Rect(x + 120, y, inner - 120, 40), keyInput, '*', 300, field);
        y += 50;

        GUI.Label(new Rect(x, y, 120, 36), "주소", label);
        urlInput = GUI.TextField(new Rect(x + 120, y, inner - 120, 40), urlInput, 200, field);
        y += 44;
        GUI.Label(new Rect(x + 120, y, inner - 120, 26), "키 발급 화면에 표시된 Base URL 과 같아야 합니다. 보통은 그대로 두면 됩니다.", small);
        y += 36;

        // 모델
        string model = QuoridorHintLLM.Model;
        GUI.Label(new Rect(x, y, 120, 36), "모델", label);
        GUI.Label(new Rect(x + 120, y, inner - 340, 36), model.Length > 0 ? model : "(연결하면 자동으로 고릅니다)", label);
        GUI.enabled = !dialogTesting && QuoridorHintLLM.AvailableModels.Count > 1;
        if (GUI.Button(new Rect(x + inner - 210, y - 2, 210, 40), "다른 모델로 바꾸기", button))
        {
            QuoridorHintLLM.CycleModel();
            StartCoroutine(TestConnection(false));
        }
        GUI.enabled = true;
        y += 54;

        GUI.enabled = !dialogTesting;
        if (GUI.Button(new Rect(x, y, 300, 46), "저장하고 연결 확인", button)) SaveAndTest();
        if (GUI.Button(new Rect(x + 315, y, 200, 46), "저장된 키 삭제", button))
        {
            QuoridorHintLLM.DeleteApiKey();
            dialogStatus = QuoridorHintLLM.HasApiKey
                ? "환경 변수 " + QuoridorHintLLM.KeyEnvVar + " 의 키는 여기서 지울 수 없습니다."
                : "키를 삭제했습니다.";
        }
        GUI.enabled = true;
        if (GUI.Button(new Rect(x + inner - 160, y, 160, 46), "닫기", button)) CloseDialog();
        y += 60;

        GUI.Label(new Rect(x, y, inner, box.yMax - 50 - y), dialogStatus, label);
        GUI.Label(new Rect(x, box.yMax - 45, inner, 40), "저장 위치: " + QuoridorHintLLM.KeyFilePath, small);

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
