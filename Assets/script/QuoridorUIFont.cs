using UnityEngine;

// Use an installed Korean font without redistributing a system font file.
public static class QuoridorUIFont
{
    static Font font;
    public static Font Get()
    {
        if (font == null)
            font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 26);
        return font;
    }
}
