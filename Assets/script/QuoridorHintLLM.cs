using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

// AI 추천 수의 "계산된 사실"을 Claude API 에 보내, 플레이어에게 보여줄 짧은 한국어 설명을 받아 온다.
// 수를 고르는 것은 강화학습 모델이고, 여기서는 문장만 만든다.
//
// API 키 (둘 중 하나, 저장소에는 절대 넣지 않는다)
//   1) 환경 변수 ANTHROPIC_API_KEY
//   2) Application.persistentDataPath/anthropic_api_key.txt 파일 (키 한 줄). 게임에서 F2 로 입력하면 여기에 저장된다
// 키가 없으면 요청하지 않고, 호출한 쪽은 템플릿 문장을 그대로 쓴다.
public static class QuoridorHintLLM
{
    public const string KeyFileName = "anthropic_api_key.txt";
    public const string DefaultModel = "claude-opus-5-5";

    private const string Endpoint = "https://api.anthropic.com/v1/messages";
    private const string ApiVersion = "2026-10-21";
    private const string FallbackBeta = "server-side-fallback-2026-07-01";
    private const int TimeoutSeconds = 20;
    private const int MaxExplanationLength = 220;

    private const string SystemPrompt =
        "너는 쿼리도(Quoridor) 보드게임을 옆에서 알려 주는 친절한 코치다. " +
        "강화학습 AI가 플레이어에게 추천한 수 하나와, 그 수에 대해 프로그램이 계산한 사실이 주어진다. " +
        "플레이어는 화면에서 추천 위치를 이미 보고 있으므로, 왜 이 수가 좋은지를 설명해 주면 된다. " +
        "주어진 사실만 근거로 삼고, 사실에 없는 보드 상황이나 앞으로의 전개는 지어내지 마라. " +
        "한국어 존댓말로 한두 문장, 전체 90자 이내로 쓴다. 숫자는 꼭 필요한 것만 쓰고, " +
        "마크다운이나 따옴표, 머리말 없이 설명 문장만 출력한다.";

    private static string cachedKey;
    private static bool keyLoaded;

    public static string KeyFilePath
    {
        get { return Path.Combine(Application.persistentDataPath, KeyFileName); }
    }

    public static bool HasApiKey
    {
        get { return !string.IsNullOrEmpty(ApiKey()); }
    }

    // 마지막 요청이 실패한 이유 (화면에 보여줄 수 있는 문장)
    public static string LastError { get; private set; } = "";

    // 지금 쓰는 키가 어디서 왔는지: "환경 변수" / "저장 파일" / ""
    public static string KeySource { get; private set; } = "";

    // 키를 파일에 저장한다. 성공하면 null, 실패하면 이유
    public static string SaveApiKey(string key)
    {
        try
        {
            File.WriteAllText(KeyFilePath, key.Trim());
        }
        catch (Exception e)
        {
            return e.Message;
        }
        keyLoaded = false;
        return null;
    }

    public static void DeleteApiKey()
    {
        try
        {
            if (File.Exists(KeyFilePath)) File.Delete(KeyFilePath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[QuoridorHintLLM] API 키 파일을 지우지 못했습니다: " + e.Message);
        }
        keyLoaded = false;
    }

    // 설명 요청. 성공하면 onDone(문장), 실패하면 onDone(null)
    public static IEnumerator Explain(QuoridorHintFacts facts, Action<string> onDone)
    {
        string key = ApiKey();
        if (string.IsNullOrEmpty(key))
        {
            LastError = "API 키가 없습니다.";
            onDone(null);
            yield break;
        }

        string model = Model();
        string prompt = facts.ToPrompt();

        // 서버 측 폴백(모델이 응답을 거절하면 다른 모델로 같은 요청을 다시 실행)은 기본 모델에서만 켠다.
        // 폴백 옵션 때문에 요청 자체가 거절(400)되면 옵션을 빼고 한 번 더 보낸다.
        bool useFallback = model == DefaultModel;

        while (true)
        {
            byte[] body = Encoding.UTF8.GetBytes(BuildBody(model, prompt, useFallback));

            using (UnityWebRequest req = new UnityWebRequest(Endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(body);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = TimeoutSeconds;
                req.SetRequestHeader("Content-Type", "application/json");
                req.SetRequestHeader("x-api-key", key);
                req.SetRequestHeader("anthropic-version", ApiVersion);
                if (useFallback) req.SetRequestHeader("anthropic-beta", FallbackBeta);

                yield return req.SendWebRequest();

                string text = req.downloadHandler != null ? req.downloadHandler.text : "";

                if (req.result != UnityWebRequest.Result.Success)
                {
                    string detail = ErrorMessage(text, req.error);
                    Debug.LogWarning("[QuoridorHintLLM] 설명 요청 실패 (" + req.responseCode + "): " + detail);

                    if (req.responseCode == 400 && useFallback)
                    {
                        useFallback = false;
                        continue;
                    }

                    LastError = Describe(req.responseCode, detail);
                    onDone(null);
                    yield break;
                }

                string result = ExtractText(text);
                LastError = (result == null) ? "응답에서 설명 문장을 찾지 못했습니다." : "";
                onDone(result);
                yield break;
            }
        }
    }

    // ---------------------------------------------------------
    // 요청 / 응답
    // ---------------------------------------------------------
    static string BuildBody(string model, string userText, bool useFallback)
    {
        // 짧은 문장 하나만 필요하므로 effort 는 low. max_tokens 는 모델의 생각(thinking) 토큰까지 포함한 상한
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":").Append(Quote(model));
        sb.Append(",\"max_tokens\":4000");
        sb.Append(",\"output_config\":{\"effort\":\"low\"}");
        if (useFallback) sb.Append(",\"fallbacks\":\"default\"");
        sb.Append(",\"system\":").Append(Quote(SystemPrompt));
        sb.Append(",\"messages\":[{\"role\":\"user\",\"content\":").Append(Quote(userText)).Append("}]}");
        return sb.ToString();
    }

    [Serializable] class Response { public string stop_reason; public Block[] content; }
    [Serializable] class Block { public string type; public string text; }
    [Serializable] class ErrorResponse { public ErrorBody error; }
    [Serializable] class ErrorBody { public string type; public string message; }

    // content 배열에서 text 블록만 모은다 (thinking 등 다른 블록은 건너뜀)
    static string ExtractText(string json)
    {
        Response res;
        try { res = JsonUtility.FromJson<Response>(json); }
        catch (Exception e)
        {
            Debug.LogWarning("[QuoridorHintLLM] 응답을 해석하지 못했습니다: " + e.Message);
            return null;
        }
        if (res == null || res.content == null) return null;

        if (res.stop_reason == "refusal")
        {
            Debug.LogWarning("[QuoridorHintLLM] 모델이 응답을 거절했습니다.");
            return null;
        }

        StringBuilder sb = new StringBuilder();
        foreach (Block b in res.content)
        {
            if (b != null && b.type == "text" && !string.IsNullOrEmpty(b.text)) sb.Append(b.text);
        }

        string text = sb.ToString().Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length == 0) return null;
        if (text.Length > MaxExplanationLength) text = text.Substring(0, MaxExplanationLength) + "…";
        return text;
    }

    // 자주 나오는 실패를 사람이 읽을 수 있는 말로 바꾼다
    static string Describe(long status, string detail)
    {
        switch (status)
        {
            case 0: return "서버에 연결하지 못했습니다. 인터넷 연결을 확인해 주세요. (" + detail + ")";
            case 401: return "API 키가 올바르지 않습니다. 키를 다시 확인해 주세요.";
            case 403: return "이 키로는 요청할 권한이 없습니다. (" + detail + ")";
            case 404: return "모델을 찾을 수 없습니다. (" + detail + ")";
            case 429: return "요청이 너무 많거나 사용 한도를 넘었습니다. 잠시 뒤 다시 시도해 주세요.";
            case 529: return "서버가 혼잡합니다. 잠시 뒤 다시 시도해 주세요.";
            default: return "오류 " + status + ": " + detail;
        }
    }

    static string ErrorMessage(string json, string fallback)
    {
        try
        {
            ErrorResponse err = JsonUtility.FromJson<ErrorResponse>(json);
            if (err != null && err.error != null && !string.IsNullOrEmpty(err.error.message))
                return err.error.type + ": " + err.error.message;
        }
        catch (Exception) { }
        return fallback;
    }

    // JSON 문자열 리터럴로 변환
    static string Quote(string s)
    {
        StringBuilder sb = new StringBuilder(s.Length + 8);
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    // ---------------------------------------------------------
    // 설정
    // ---------------------------------------------------------
    static string ApiKey()
    {
        if (keyLoaded) return cachedKey;
        keyLoaded = true;

        string source = "환경 변수";
        string key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrEmpty(key) || key.Trim().Length == 0)
        {
            source = "저장 파일";
            key = "";
            try
            {
                if (File.Exists(KeyFilePath)) key = File.ReadAllText(KeyFilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[QuoridorHintLLM] API 키 파일을 읽지 못했습니다: " + e.Message);
            }
        }

        cachedKey = string.IsNullOrEmpty(key) ? "" : key.Trim();
        KeySource = cachedKey.Length > 0 ? source : "";
        return cachedKey;
    }

    // 환경 변수 QUORIDOR_HINT_MODEL 로 다른 모델을 지정할 수 있다 (예: claude-haiku-5-5)
    static string Model()
    {
        string model = Environment.GetEnvironmentVariable("QUORIDOR_HINT_MODEL");
        return string.IsNullOrEmpty(model) ? DefaultModel : model.Trim();
    }
}
