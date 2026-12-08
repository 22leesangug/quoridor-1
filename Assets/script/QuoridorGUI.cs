using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 코드로 그리는 화면(AI 코치, 온라인 로비)이 같이 쓰는 글꼴·색·배치 도구.
// 화면 높이 1080 을 기준으로 그리고, 실제 화면 크기에 맞춰 확대/축소한다.
public static class QuoridorGUI
{
    public const float RefHeight = 1080f;

    public static readonly Color PanelColor = new Color(0.11f, 0.12f, 0.16f, 1f);
    public static readonly Color PanelLightColor = new Color(0.17f, 0.19f, 0.25f, 1f);
    public static readonly Color DimColor = new Color(0f, 0f, 0f, 0.65f);
    public static readonly Color AccentColor = new Color(0.45f, 0.75f, 1f);
    public static readonly Color TextColor = new Color(0.88f, 0.88f, 0.88f);
    public static readonly Color MutedColor = new Color(0.62f, 0.65f, 0.7f);
    public static readonly Color WarnColor = new Color(1f, 0.45f, 0.4f);
    public static readonly Color GoodColor = new Color(0.4f, 0.85f, 0.45f);

    public static GUIStyle Title { get; private set; }     // 34 굵게
    public static GUIStyle Heading { get; private set; }   // 24 굵게
    public static GUIStyle Text { get; private set; }      // 20 줄바꿈
    public static GUIStyle Small { get; private set; }     // 17 줄바꿈
    public static GUIStyle Button { get; private set; }    // 22 굵게
    public static GUIStyle SmallButton { get; private set; } // 18
    public static GUIStyle Field { get; private set; }     // 입력칸 22

    static readonly Dictionary<int, Texture2D> textures = new Dictionary<int, Texture2D>();

    // OnGUI 안에서 가장 먼저 호출한다
    public static void Ensure()
    {
        if (Title != null && Title.font != null) return;

        Font font = QuoridorUIFont.Get();

        Title = new GUIStyle(GUI.skin.label) { font = font, fontSize = 34, fontStyle = FontStyle.Bold };
        Title.normal.textColor = Color.white;

        Heading = new GUIStyle(GUI.skin.label) { font = font, fontSize = 24, fontStyle = FontStyle.Bold, wordWrap = true };
        Heading.normal.textColor = Color.white;

        Text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 20, wordWrap = true };
        Text.normal.textColor = TextColor;

        Small = new GUIStyle(GUI.skin.label) { font = font, fontSize = 17, wordWrap = true };
        Small.normal.textColor = MutedColor;

        Button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 22, fontStyle = FontStyle.Bold };
        SmallButton = new GUIStyle(GUI.skin.button) { font = font, fontSize = 18 };

        Field = new GUIStyle(GUI.skin.textField) { font = font, fontSize = 22, alignment = TextAnchor.MiddleLeft };
        Field.padding = new RectOffset(10, 10, 4, 4);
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
