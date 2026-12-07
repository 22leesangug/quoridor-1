using System.Collections.Generic;
using UnityEngine;

// 게임 씬의 배경: 서재 책상 위에 보드가 놓인 모습.
// 카메라가 위에서 비스듬히 내려다보기 때문에 벽이나 책장은 보이지 않는다. 그래서 책상 상판과
// 그 위의 소품(책 더미, 머그잔, 스탠드, 펼친 공책과 펜)으로 서재 분위기를 낸다.
// 씬 파일은 바꾸지 않고 GameManager 가 시작할 때 코드로 만든다. 텍스처도 코드로 그린다.
// 게임 규칙·충돌과 무관하도록 모든 소품은 충돌체가 없다.
public class QuoridorStudyBackdrop : MonoBehaviour
{
    // 소품이 카메라 앞쪽 평면을 넘으면 잘려 보인다. 두 카메라(앞/뒤에서 55도로 내려다봄) 모두에서
    // 안전하려면 0.82 × 높이 + 0.57 × |z| 가 60 보다 작아야 한다. 아래 배치는 이 조건을 지킨다.

    private const float DeskTopY = -1.6f; // 보드 받침(floor) 바로 아래

    private readonly List<Object> owned = new List<Object>(); // 직접 만든 재질·텍스처·메시 (끝날 때 지운다)
    private Transform root;
    private Shader litShader;
    private Texture2D vignette;

    private Color oldAmbient;
    private UnityEngine.Rendering.AmbientMode oldAmbientMode;
    private bool ambientChanged;

    void Start()
    {
        litShader = Shader.Find("Standard");
        if (litShader == null)
        {
            // 빌드에 Standard 셰이더가 빠져 있으면 씬에서 쓰는 재질의 셰이더를 빌려 쓴다
            Renderer any = FindObjectOfType<MeshRenderer>();
            if (any != null && any.sharedMaterial != null) litShader = any.sharedMaterial.shader;
        }
        if (litShader == null) return;

        root = new GameObject("Study backdrop").transform;

        BuildDesk();
        BuildBooks();
        BuildMug();
        BuildLamp();
        BuildNotebook();
        SetMood();
        vignette = MakeVignette();
    }

    // ---------------------------------------------------------
    // 만들기 도구
    // ---------------------------------------------------------
    Material Mat(Color color, float smoothness = 0.2f, Texture2D texture = null)
    {
        Material m = new Material(litShader);
        m.color = color;
        if (texture != null) m.mainTexture = texture;
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        owned.Add(m);
        return m;
    }

    Transform Part(PrimitiveType type, Transform parent, Vector3 localPosition, Vector3 localScale, Material material, Vector3 localEuler = default(Vector3))
    {
        GameObject go = GameObject.CreatePrimitive(type);
        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col); // 말·벽의 물리 판정에 끼어들지 않게
        go.name = type.ToString();
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localEulerAngles = localEuler;
        go.transform.localScale = localScale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go.transform;
    }

    Transform Group(string name, Vector3 position, float yaw)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(root, false);
        t.position = position;
        t.rotation = Quaternion.Euler(0f, yaw, 0f);
        return t;
    }

    // ---------------------------------------------------------
    // 책상 상판 (화면 밖까지 넓게 깔아 가장자리가 보이지 않는다)
    // ---------------------------------------------------------
    void BuildDesk()
    {
        Texture2D wood = MakeWoodTexture();
        Material m = Mat(Color.white, 0.32f, wood);
        m.mainTextureScale = new Vector2(2f, 2f);
        Transform desk = Part(PrimitiveType.Cube, root, new Vector3(0f, DeskTopY - 2f, 0f), new Vector3(900f, 4f, 700f), m);
        desk.name = "Desk top";
        desk.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // 나뭇결: 길이 방향으로 길게 늘어난 무늬 + 가는 결 + 널빤지 이음매
    Texture2D MakeWoodTexture()
    {
        const int w = 512, h = 512;
        Texture2D t = new Texture2D(w, h, TextureFormat.RGB24, true);
        t.wrapMode = TextureWrapMode.Repeat;
        Color dark = new Color(0.20f, 0.115f, 0.065f);
        Color light = new Color(0.36f, 0.215f, 0.12f);
        Color[] px = new Color[w * h];
        const int planks = 4;
        for (int y = 0; y < h; y++)
        {
            int plank = y * planks / h;
            float seam = Mathf.Abs((y * planks % h) / (float)h - 0.0f);
            bool onSeam = seam < 0.012f;
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w, v = y / (float)h;
                float offset = plank * 17.3f;
                float broad = Mathf.PerlinNoise(u * 2.2f + offset, v * 9f + offset);
                float grain = Mathf.PerlinNoise(u * 5f + offset, v * 120f);
                float ring = Mathf.Sin((v * 60f + broad * 7f) * Mathf.PI) * 0.5f + 0.5f;
                float k = Mathf.Clamp01(broad * 0.55f + grain * 0.25f + ring * 0.2f + (plank % 2 == 0 ? 0.04f : -0.04f));
                Color c = Color.Lerp(dark, light, k);
                if (onSeam) c *= 0.55f;
                px[y * w + x] = c;
            }
        }
        t.SetPixels(px);
        t.Apply(true);
        owned.Add(t);
        return t;
    }

    // ---------------------------------------------------------
    // 책 더미 (왼쪽)
    // ---------------------------------------------------------
    void BuildBooks()
    {
        Material pages = Mat(new Color(0.90f, 0.86f, 0.76f), 0.05f);
        Transform stack = Group("Books", new Vector3(-104f, DeskTopY, -36f), 8f);

        float y = 0f;
        y = Book(stack, y, new Vector3(62f, 9f, 86f), new Color(0.36f, 0.09f, 0.10f), pages, 0f, Vector2.zero);
        y = Book(stack, y, new Vector3(56f, 7f, 80f), new Color(0.10f, 0.22f, 0.33f), pages, -7f, new Vector2(2f, -2f));
        Book(stack, y, new Vector3(48f, 6f, 70f), new Color(0.16f, 0.27f, 0.17f), pages, 11f, new Vector2(-3f, 3f));
    }

    // 책 한 권을 쌓고, 그 위 높이를 돌려준다. size = (가로, 두께, 세로)
    float Book(Transform parent, float baseY, Vector3 size, Color cover, Material pages, float yaw, Vector2 offset)
    {
        Transform book = new GameObject("Book").transform;
        book.SetParent(parent, false);
        book.localPosition = new Vector3(offset.x, baseY, offset.y);
        book.localEulerAngles = new Vector3(0f, yaw, 0f);

        Material coverMat = Mat(cover, 0.28f);
        float board = 0.9f; // 표지 두께
        // 속지 (표지보다 조금 안쪽)
        Part(PrimitiveType.Cube, book, new Vector3(1.2f, size.y / 2f, 0f), new Vector3(size.x - 3.6f, size.y - board * 2f, size.z - 3f), pages);
        // 앞·뒤 표지, 책등
        Part(PrimitiveType.Cube, book, new Vector3(0f, board / 2f, 0f), new Vector3(size.x, board, size.z), coverMat);
        Part(PrimitiveType.Cube, book, new Vector3(0f, size.y - board / 2f, 0f), new Vector3(size.x, board, size.z), coverMat);
        Part(PrimitiveType.Cube, book, new Vector3(-size.x / 2f + board / 2f, size.y / 2f, 0f), new Vector3(board, size.y, size.z), coverMat);
        // 표지의 금색 띠
        Material gold = Mat(new Color(0.78f, 0.62f, 0.28f), 0.5f);
        Part(PrimitiveType.Cube, book, new Vector3(0f, size.y + 0.02f, size.z * 0.30f), new Vector3(size.x * 0.62f, 0.06f, 1.4f), gold);
        Part(PrimitiveType.Cube, book, new Vector3(0f, size.y + 0.02f, -size.z * 0.30f), new Vector3(size.x * 0.62f, 0.06f, 1.4f), gold);
        return baseY + size.y;
    }

    // ---------------------------------------------------------
    // 머그잔 (왼쪽 위)
    // ---------------------------------------------------------
    void BuildMug()
    {
        Transform mug = Group("Mug", new Vector3(-112f, DeskTopY, 48f), 0f);
        Material ceramic = Mat(new Color(0.88f, 0.86f, 0.80f), 0.6f);
        Material coffee = Mat(new Color(0.20f, 0.11f, 0.06f), 0.3f);
        Material saucer = Mat(new Color(0.80f, 0.78f, 0.72f), 0.55f);

        // 원기둥의 기본 높이는 2 이므로 y 스케일은 원하는 높이의 절반
        Part(PrimitiveType.Cylinder, mug, new Vector3(0f, 0.8f, 0f), new Vector3(46f, 0.8f, 46f), saucer);          // 받침
        Part(PrimitiveType.Cylinder, mug, new Vector3(0f, 12.6f, 0f), new Vector3(28f, 11f, 28f), ceramic);         // 몸통
        Part(PrimitiveType.Cylinder, mug, new Vector3(0f, 23.3f, 0f), new Vector3(24.5f, 0.4f, 24.5f), coffee);     // 커피
        // 손잡이: 가는 조각 세 개로 ㄷ 모양
        Part(PrimitiveType.Cube, mug, new Vector3(16.5f, 18f, 0f), new Vector3(7f, 2.6f, 3.2f), ceramic);
        Part(PrimitiveType.Cube, mug, new Vector3(16.5f, 8f, 0f), new Vector3(7f, 2.6f, 3.2f), ceramic);
        Part(PrimitiveType.Cube, mug, new Vector3(19.5f, 13f, 0f), new Vector3(2.6f, 12.6f, 3.2f), ceramic);
    }

    // ---------------------------------------------------------
    // 스탠드 (오른쪽): 초록 갓의 서재용 스탠드 + 따뜻한 불빛
    // ---------------------------------------------------------
    void BuildLamp()
    {
        Transform lamp = Group("Desk lamp", new Vector3(112f, DeskTopY, 22f), 0f);
        Material brass = Mat(new Color(0.62f, 0.47f, 0.20f), 0.7f);
        if (brass.HasProperty("_Metallic")) brass.SetFloat("_Metallic", 0.8f);
        Material shade = Mat(new Color(0.07f, 0.30f, 0.18f), 0.75f);

        Part(PrimitiveType.Cylinder, lamp, new Vector3(0f, 1.6f, 0f), new Vector3(30f, 1.6f, 30f), brass);  // 받침
        Part(PrimitiveType.Cylinder, lamp, new Vector3(0f, 17f, 0f), new Vector3(3.4f, 15f, 3.4f), brass);  // 기둥
        // 갓: 옆으로 누운 캡슐 (보드 쪽으로 길게)
        Part(PrimitiveType.Capsule, lamp, new Vector3(-4f, 34f, 0f), new Vector3(20f, 22f, 20f), shade, new Vector3(0f, 0f, 90f));
        // 갓 아래의 빛나는 부분
        Material glow = Mat(new Color(1f, 0.90f, 0.66f), 0f);
        glow.EnableKeyword("_EMISSION");
        if (glow.HasProperty("_EmissionColor")) glow.SetColor("_EmissionColor", new Color(1f, 0.82f, 0.5f) * 1.6f);
        Part(PrimitiveType.Cube, lamp, new Vector3(-4f, 26.6f, 0f), new Vector3(34f, 1.2f, 10f), glow);

        // 스탠드 불빛: 보드 오른쪽에서 따뜻하게 번진다 (그림자는 기존 방향광만 만든다)
        GameObject lightObject = new GameObject("Lamp light");
        lightObject.transform.SetParent(lamp, false);
        lightObject.transform.localPosition = new Vector3(-10f, 30f, 0f);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.76f, 0.46f);
        light.range = 210f;
        light.intensity = 1.5f;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
    }

    // ---------------------------------------------------------
    // 펼친 공책과 펜 (오른쪽 아래)
    // ---------------------------------------------------------
    void BuildNotebook()
    {
        Transform note = Group("Notebook", new Vector3(104f, DeskTopY, -34f), -9f);
        Material cover = Mat(new Color(0.13f, 0.11f, 0.10f), 0.3f);
        Material paper = Mat(Color.white, 0.05f, MakeRuledPaper());

        Part(PrimitiveType.Cube, note, new Vector3(0f, 0.5f, 0f), new Vector3(70f, 1f, 50f), cover);
        Part(PrimitiveType.Cube, note, new Vector3(-17f, 1.5f, 0f), new Vector3(33f, 1.2f, 47f), paper);
        Part(PrimitiveType.Cube, note, new Vector3(17f, 1.5f, 0f), new Vector3(33f, 1.2f, 47f), paper);

        // 펜: 공책 위에 비스듬히
        Transform pen = new GameObject("Pen").transform;
        pen.SetParent(note, false);
        pen.localPosition = new Vector3(14f, 3.4f, -4f);
        pen.localEulerAngles = new Vector3(0f, 34f, 0f);
        Material body = Mat(new Color(0.07f, 0.09f, 0.20f), 0.75f);
        Material gold = Mat(new Color(0.80f, 0.64f, 0.28f), 0.7f);
        Part(PrimitiveType.Cylinder, pen, Vector3.zero, new Vector3(2.4f, 15f, 2.4f), body, new Vector3(90f, 0f, 0f));
        Part(PrimitiveType.Cylinder, pen, new Vector3(0f, 0f, 16.5f), new Vector3(1.5f, 1.8f, 1.5f), gold, new Vector3(90f, 0f, 0f));
        Part(PrimitiveType.Cylinder, pen, new Vector3(0f, 0f, 4f), new Vector3(2.6f, 0.5f, 2.6f), gold, new Vector3(90f, 0f, 0f));
    }

    // 줄 쳐진 종이
    Texture2D MakeRuledPaper()
    {
        const int w = 64, h = 256;
        Texture2D t = new Texture2D(w, h, TextureFormat.RGB24, true);
        Color paper = new Color(0.93f, 0.90f, 0.81f);
        Color line = new Color(0.62f, 0.68f, 0.78f);
        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            bool ruled = y % 16 == 0 && y > 16 && y < h - 16;
            for (int x = 0; x < w; x++) px[y * w + x] = ruled && x > 5 && x < w - 5 ? line : paper;
        }
        t.SetPixels(px);
        t.Apply(true);
        owned.Add(t);
        return t;
    }

    // ---------------------------------------------------------
    // 분위기: 따뜻하고 조금 어두운 실내
    // ---------------------------------------------------------
    void SetMood()
    {
        oldAmbientMode = RenderSettings.ambientMode;
        oldAmbient = RenderSettings.ambientLight;
        ambientChanged = true;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.44f, 0.39f, 0.34f);

        // 책상이 화면을 다 덮지만, 혹시 가장자리가 보이더라도 하늘색 대신 어두운 색이 보이게 한다
        foreach (Camera cam in FindObjectsOfType<Camera>(true))
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.035f, 0.025f);
        }
    }

    // 화면 가장자리를 어둡게 (스탠드 불빛 아래에 판이 놓인 느낌)
    Texture2D MakeVignette()
    {
        const int size = 256;
        Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Clamp;
        Color[] px = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.4142f;         // 0(가운데) ~ 1(모서리)
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.52f, 1.0f, d)) * 0.62f;
                px[y * size + x] = new Color(0.03f, 0.02f, 0.01f, a);
            }
        }
        t.SetPixels(px);
        t.Apply(false);
        t.hideFlags = HideFlags.HideAndDontSave;
        owned.Add(t);
        return t;
    }

    void OnGUI()
    {
        if (vignette == null || Event.current.type != EventType.Repaint) return;
        GUI.depth = 100; // 다른 모든 화면 요소(HUD, 메뉴)보다 먼저 그려 그 뒤에 깔린다
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), vignette, ScaleMode.StretchToFill, true);
    }

    void OnDestroy()
    {
        if (ambientChanged)
        {
            RenderSettings.ambientMode = oldAmbientMode;
            RenderSettings.ambientLight = oldAmbient;
        }
        if (root != null) Destroy(root.gameObject);
        foreach (Object o in owned) if (o != null) Destroy(o);
        owned.Clear();
    }
}
