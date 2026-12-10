using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 코드로 그리는 화면(규칙, 기록, 온라인 로비, AI 코치, 게임 중 메뉴)이 같이 쓰는 글꼴·색·배치 도구.
// 모양은 게임 설정 창(BoardSettingsStyle)을 따른다: 짙은 회색 판, 나무 테두리, 크림색 글자, 입체 버튼.
// 화면 높이 1080 을 기준으로 그리고, 실제 화면 크기에 맞춰 확대/축소한다.
public static class QuoridorGUI
{
    public const float RefHeight = 1080f;

    public static readonly Color PanelColor = new Color32(44, 47, 49, 255);      // 창 바탕 (설정 창과 같은 색)
    public static readonly Color PanelLightColor = new Color32(30, 33, 35, 255); // 창 안의 칸 (바탕보다 어둡게 파인 느낌)
    public static readonly Color DimColor = new Color(0f, 0f, 0f, 0.6f);
    public static readonly Color FrameColor = new Color32(118, 77, 48, 255);     // 나무 테두리
    public static readonly Color WoodColor = new Color32(190, 128, 69, 255);     // 위쪽 강조선
    public static readonly Color LineColor = new Color32(92, 68, 51, 255);       // 제목 아래 줄
    public static readonly Color AccentColor = new Color32(226, 166, 99, 255);
    public static readonly Color TextColor = new Color32(243, 234, 218, 255);
    public static readonly Color MutedColor = new Color32(176, 168, 154, 255);
    public static readonly Color WarnColor = new Color(1f, 0.5f, 0.42f);
    public static readonly Color GoodColor = new Color(0.55f, 0.85f, 0.5f);

    static readonly Color32 FaceColor = new Color32(71, 75, 76, 255);        // 보통 버튼
    static readonly Color32 PrimaryFaceColor = new Color32(152, 99, 53, 255); // 주 버튼 (게임 시작 등)
    static readonly Color32 SelectedFaceColor = new Color32(130, 85, 49, 255); // 골라 둔 항목
    static readonly Color32 FieldColor = new Color32(24, 28, 31, 255);

    public static GUIStyle Title { get; private set; }     // 34 굵게
    public static GUIStyle Heading { get; private set; }   // 24 굵게
    public static GUIStyle Text { get; private set; }      // 20 줄바꿈
    public static GUIStyle Small { get; private set; }     // 17 줄바꿈
    public static GUIStyle Button { get; private set; }    // 22 굵게
    public static GUIStyle SmallButton { get; private set; } // 18
    public static GUIStyle PrimaryButton { get; private set; } // 24 굵게, 나무색
    public static GUIStyle Field { get; private set; }     // 입력칸 22

    static readonly Dictionary<int, Texture2D> textures = new Dictionary<int, Texture2D>();

    // OnGUI 안에서 가장 먼저 호출한다
    public static void Ensure()
    {
        if (Title != null && Title.font != null) return;

        Font font = QuoridorUIFont.Get();

        Title = new GUIStyle(GUI.skin.label) { font = font, fontSize = 36, fontStyle = FontStyle.Bold };
        Title.normal.textColor = TextColor;

        Heading = new GUIStyle(GUI.skin.label) { font = font, fontSize = 24, fontStyle = FontStyle.Bold, wordWrap = true };
        Heading.normal.textColor = TextColor;

        Text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 20, wordWrap = true };
        Text.normal.textColor = TextColor;

        Small = new GUIStyle(GUI.skin.label) { font = font, fontSize = 17, wordWrap = true };
        Small.normal.textColor = MutedColor;

        // 한글 글꼴은 줄 높이가 글자 크기보다 커서, 칸 높이에 딱 맞추면 글자 아래쪽이 잘린다. 칸을 넘어도 끝까지 그린다.
        Title.clipping = Heading.clipping = Text.clipping = Small.clipping = TextClipping.Overflow;

        Button = BevelStyle(font, 22, FaceColor);
        SmallButton = BevelStyle(font, 18, FaceColor);
        PrimaryButton = BevelStyle(font, 24, PrimaryFaceColor);

        Field = new GUIStyle(GUI.skin.textField) { font = font, fontSize = 22, alignment = TextAnchor.MiddleLeft };
        Field.padding = new RectOffset(12, 12, 4, 4);
        Field.border = new RectOffset(2, 2, 2, 2);
        Texture2D field = Bordered(FieldColor, new Color32(70, 62, 54, 255));
        Texture2D fieldFocus = Bordered(FieldColor, WoodColor);
        Field.normal.background = Field.hover.background = field;
        Field.focused.background = Field.active.background = fieldFocus;
        Field.normal.textColor = Field.hover.textColor = Field.focused.textColor = Field.active.textColor = TextColor;
        GUI.skin.settings.cursorColor = TextColor;
        GUI.skin.settings.selectionColor = new Color(0.74f, 0.5f, 0.27f, 0.55f);
    }

    // 설정 창의 버튼처럼 위·왼쪽은 밝고 아래·오른쪽은 어두운 입체 버튼
    static GUIStyle BevelStyle(Font font, int size, Color32 face)
    {
        GUIStyle s = new GUIStyle(GUI.skin.button) { font = font, fontSize = size, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        s.border = new RectOffset(4, 4, 4, 5);
        s.padding = new RectOffset(10, 10, 4, 6);
        s.margin = new RectOffset(3, 3, 3, 3);
        Color lighter = Color.Lerp(face, Color.white, 0.16f), darker = Color.Lerp(face, Color.black, 0.22f);
        s.normal.background = Bevel(face);
        s.hover.background = s.focused.background = Bevel(lighter);
        s.active.background = Bevel(darker);
        // 켜진 상태(선택된 항목)는 나무색
        s.onNormal.background = s.onFocused.background = Bevel(SelectedFaceColor);
        s.onHover.background = Bevel(Color.Lerp(SelectedFaceColor, Color.white, 0.12f));
        s.onActive.background = Bevel(Color.Lerp(SelectedFaceColor, Color.black, 0.2f));
        s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor = TextColor;
        s.onNormal.textColor = s.onHover.textColor = s.onActive.textColor = s.onFocused.textColor = TextColor;
        return s;
    }

    static Texture2D Bevel(Color face)
    {
        const int n = 16;
        Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
        Color top = Color.Lerp(face, Color.white, 0.38f), left = Color.Lerp(face, Color.white, 0.18f);
        Color right = Color.Lerp(face, Color.black, 0.3f), bottom = new Color32(28, 30, 29, 255);
        for (int y = 0; y < n; y++)       // 텍스처의 y = 0 이 아래쪽
            for (int x = 0; x < n; x++)
            {
                Color c = face;
                if (y < 4) c = bottom;
                else if (y >= n - 3) c = top;
                else if (x < 3) c = left;
                else if (x >= n - 3) c = right;
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    static Texture2D Bordered(Color fill, Color border)
    {
        const int n = 8;
        Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                t.SetPixel(x, y, (x < 2 || y < 2 || x >= n - 2 || y >= n - 2) ? border : fill);
        t.Apply();
        return t;
    }

    // 화면 전체를 어둡게 덮는다 (뒤의 메뉴·보드가 비쳐 보인다)
    public static void Dim(float width)
    {
        Fill(new Rect(-4000f, -4000f, width + 8000f, RefHeight + 8000f), DimColor);
    }

    // 설정 창과 같은 틀: 그림자, 나무 테두리, 짙은 바탕, 위쪽 강조선
    public static void Window(Rect r)
    {
        Fill(new Rect(r.x + 5f, r.y + 7f, r.width + 10f, r.height + 10f), new Color(0f, 0f, 0f, 0.5f));
        Fill(new Rect(r.x - 5f, r.y - 5f, r.width + 10f, r.height + 10f), FrameColor);
        Fill(r, PanelColor);
        Fill(new Rect(r.x, r.y, r.width, 4f), WoodColor);
    }

    // 창 제목과 그 아래 줄, 오른쪽 위 닫기(×) 버튼. 닫기를 눌렀으면 true. 내용은 r.y + 124 부터 그리면 된다.
    public static bool WindowHeader(Rect r, string title, bool closeButton = true)
    {
        Label(new Rect(r.x + 48f, r.y + 34f, r.width - 190f, 64f), title, Title, TextColor, TextAnchor.MiddleLeft);
        Fill(new Rect(r.x + 48f, r.y + 106f, r.width - 96f, 2f), LineColor);
        return closeButton && GUI.Button(new Rect(r.xMax - 112f, r.y + 40f, 64f, 52f), "×", PrimaryButtonless());
    }

    static GUIStyle closeStyle;
    static GUIStyle PrimaryButtonless()
    {
        if (closeStyle == null || closeStyle.font == null) closeStyle = new GUIStyle(Button) { fontSize = 30 };
        return closeStyle;
    }

    // 체크 상자 + 글. 누르면 값이 바뀐다.
    public static bool Toggle(Rect r, bool value, string label)
    {
        Rect box = new Rect(r.x, r.y + (r.height - 28f) / 2f, 28f, 28f);
        Fill(box, GUI.enabled ? (Color)new Color32(70, 62, 54, 255) : new Color(0.27f, 0.24f, 0.21f, 0.5f));
        Fill(new Rect(box.x + 2f, box.y + 2f, 24f, 24f), FieldColor);
        if (value) Fill(new Rect(box.x + 6f, box.y + 6f, 16f, 16f), GUI.enabled ? WoodColor : (Color)LineColor);
        Label(new Rect(r.x + 40f, r.y, r.width - 40f, r.height), label, Text, GUI.enabled ? TextColor : MutedColor, TextAnchor.MiddleLeft);
        if (GUI.Button(r, GUIContent.none, GUIStyle.none)) value = !value;
        return value;
    }

    // 기준 높이 1080 좌표계로 바꾼다. 돌려주는 값은 그 좌표계에서의 화면 너비.
    public static float Begin(out Matrix4x4 oldMatrix)
    {
        Ensure();
        float scale = Screen.height / RefHeight;
        oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        return Screen.width / scale;
    }

    // 메뉴 씬의 캔버스(1920x1080 기준, 화면 가운데 정렬)와 같은 좌표계로 바꾼다
    public static void BeginCanvas(out Matrix4x4 oldMatrix)
    {
        Ensure();
        float scale = Mathf.Min(Screen.width / 1920f, Screen.height / RefHeight);
        Vector3 offset = new Vector3((Screen.width - 1920f * scale) / 2f, (Screen.height - RefHeight * scale) / 2f, 0f);
        oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(scale, scale, 1f));
    }

    public static void End(Matrix4x4 oldMatrix)
    {
        GUI.matrix = oldMatrix;
    }

    public static Texture2D Tex(Color c)
    {
        Color32 c32 = c;
        int key = (c32.r << 24) | (c32.g << 16) | (c32.b << 8) | c32.a;
        Texture2D t;
        if (textures.TryGetValue(key, out t) && t != null) return t;

        t = new Texture2D(1, 1);
        t.SetPixel(0, 0, c);
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        textures[key] = t;
        return t;
    }

    public static void Fill(Rect r, Color c)
    {
        GUI.DrawTexture(r, Tex(c));
    }

    // 색을 바꿔 한 번 그린다 (스타일 원본은 그대로)
    public static void Label(Rect r, string text, GUIStyle style, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
    {
        Color oldColor = style.normal.textColor;
        TextAnchor oldAnchor = style.alignment;
        style.normal.textColor = color;
        style.alignment = anchor;
        GUI.Label(r, text, style);
        style.normal.textColor = oldColor;
        style.alignment = oldAnchor;
    }

    // 줄바꿈되는 글을 그리고, 차지한 높이를 돌려준다
    public static float Paragraph(float x, float y, float width, string text, GUIStyle style, Color color)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float h = style.CalcHeight(new GUIContent(text), width);
        Label(new Rect(x, y, width, h), text, style, color);
        return h;
    }

    // Paragraph 와 같지만 draw 가 false 면 그리지 않고 높이만 잰다 (스크롤 영역의 전체 높이를 미리 구할 때)
    public static float Paragraph(bool draw, float x, float y, float width, string text, GUIStyle style, Color color)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (draw) return Paragraph(x, y, width, text, style, color);
        Ensure();
        return style.CalcHeight(new GUIContent(text), width);
    }

    // 가로 막대 (비율 0~1)
    public static void Bar(Rect r, float fraction, Color color)
    {
        Fill(r, PanelLightColor);
        if (fraction > 0f) Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(fraction), r.height), color);
    }

    // 씬에 있는 버튼 하나를 복제해 새 버튼을 만든다 (모양이 기존 메뉴와 같아진다. 씬 파일은 바꾸지 않는다).
    // 원본을 찾지 못하면 null
    public static Button CloneButton(string sourceName, Vector2 anchoredPosition, string label, UnityEngine.Events.UnityAction onClick)
    {
        GameObject source = GameObject.Find(sourceName);
        if (source == null || source.GetComponent<Button>() == null) return null;

        GameObject copy = Object.Instantiate(source, source.transform.parent);
        copy.name = label + " Button";
        RectTransform rect = copy.GetComponent<RectTransform>();
        if (rect != null) rect.anchoredPosition = anchoredPosition;

        Button button = copy.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent(); // 원본에 연결돼 있던 동작은 버린다
        button.onClick.AddListener(onClick);

        TMPro.TMP_Text tmp = copy.GetComponentInChildren<TMPro.TMP_Text>(true);
        if (tmp != null) tmp.text = label;
        else
        {
            Text text = copy.GetComponentInChildren<Text>(true);
            if (text != null) text.text = label;
        }
        return button;
    }

    // 코드로 그린 화면이 전체를 덮는 동안, 씬의 uGUI 캔버스를 숨겨 뒤쪽 버튼이 눌리지 않게 한다.
    // 돌려받은 목록을 ShowCanvases 에 넘기면 원래대로 돌아온다.
    public static List<Canvas> HideCanvases()
    {
        List<Canvas> hidden = new List<Canvas>();
        foreach (Canvas c in Object.FindObjectsOfType<Canvas>())
        {
            if (!c.enabled) continue;
            c.enabled = false;
            hidden.Add(c);
        }
        return hidden;
    }

    public static void ShowCanvases(List<Canvas> hidden)
    {
        if (hidden == null) return;
        foreach (Canvas c in hidden) if (c != null) c.enabled = true;
        hidden.Clear();
    }
}
