using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

// AI 추천 수의 "계산된 사실"을 LLM API 에 보내, 플레이어에게 보여줄 짧은 한국어 설명을 받아 온다.
// 수를 고르는 것은 강화학습 모델이고, 여기서는 문장만 만든다.
//
// 사용하는 API: 금오공대 AI(kumohai.kumoh.ac.kr)의 API Gateway (BAZE Gateway, OpenAI Chat Completions 호환)
//   - 키 발급: https://kumohai.kumoh.ac.kr/dashboard/developers?tab=keys
//   - 요청: POST {BaseUrl}/chat/completions/   (Authorization: Bearer <키>)
//   - 모델 목록: GET {BaseUrl}/models/?type=llm
//
// API 키 (둘 중 하나, 저장소에는 절대 넣지 않는다)
//   1) 환경 변수 BAZE_API_KEY
//   2) Application.persistentDataPath/quoridor_hint_api_key.txt 파일 (키 한 줄). 게임에서 F2 로 입력하면 여기에 저장된다
// 키가 없으면 요청하지 않고, 호출한 쪽은 템플릿 문장을 그대로 쓴다.
public static class QuoridorHintLLM
{
    public const string KeyPageUrl = "https://kumohai.kumoh.ac.kr/dashboard/developers?tab=keys";
    public const string KeyFileName = "quoridor_hint_api_key.txt";
    public const string KeyEnvVar = "BAZE_API_KEY";
    public const string DefaultBaseUrl = "https://api.baze.co/v1/gateway";

    private const string BaseUrlPref = "HintApiBaseUrl";
    private const string ModelPref = "HintApiModel";
    private const int TimeoutSeconds = 30;
    private const int MaxExplanationLength = 220;

    // 추론형 모델은 생각에 쓰는 토큰도 이 한도에 포함되므로 넉넉하게 둔다 (게이트웨이 문서 권장)
    private const int MaxTokens = 16000;

    // 모델을 고르지 않았을 때 목록에서 먼저 찾는 순서 (없으면 claude 계열, 그것도 없으면 목록의 첫 모델)
    private static readonly string[] PreferredModels =
    {
        "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5", "claude-sonnet-5", "claude-haiku-5-5"
    };

    private const string SystemPrompt =
        "너는 쿼리도(Quoridor) 보드게임을 옆에서 알려 주는 친절한 코치다. " +
        "강화학습 AI가 플레이어에게 추천한 수 하나와, 그 수에 대해 프로그램이 계산한 사실이 주어진다. " +
        "플레이어는 화면에서 추천 위치를 이미 보고 있으므로, 왜 이 수가 좋은지를 설명해 주면 된다. " +
        "주어진 사실만 근거로 삼고, 사실에 없는 보드 상황이나 앞으로의 전개는 지어내지 마라. " +
        "한국어 존댓말로 한두 문장, 전체 90자 이내로 쓴다. 숫자는 꼭 필요한 것만 쓰고, " +
        "마크다운이나 따옴표, 머리말 없이 설명 문장만 출력한다.";

    private static string cachedKey;
    private static bool keyLoaded;
    private static readonly List<string> models = new List<string>();

    // ---------------------------------------------------------
    // 설정
    // ---------------------------------------------------------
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

    // 게이트웨이 주소 (끝의 / 는 뺀다). 키를 발급한 화면에 표시된 "Base URL" 과 같아야 한다
    public static string BaseUrl
    {
        get
        {
            string url = PlayerPrefs.GetString(BaseUrlPref, "");
            return string.IsNullOrEmpty(url) ? DefaultBaseUrl : url;
        }
        set
        {
            string url = (value ?? "").Trim().TrimEnd('/');
            if (url.Length == 0 || url == DefaultBaseUrl) PlayerPrefs.DeleteKey(BaseUrlPref);
            else PlayerPrefs.SetString(BaseUrlPref, url);
            PlayerPrefs.Save();
            models.Clear();
        }
    }

    // 설명에 쓰는 모델 ("" 이면 첫 요청 때 목록에서 자동으로 고른다)
    public static string Model
    {
        get { return PlayerPrefs.GetString(ModelPref, ""); }
        private set
        {
            PlayerPrefs.SetString(ModelPref, value ?? "");
            PlayerPrefs.Save();
        }
    }

    // 마지막으로 받아 온 사용 가능한 채팅 모델 목록
    public static IList<string> AvailableModels { get { return models; } }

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
        models.Clear();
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
        models.Clear();
    }

    // 목록의 다음 모델로 바꾼다 (목록을 받아 온 뒤에만 동작)
    public static void CycleModel()
    {
        if (models.Count == 0) return;
        int index = models.IndexOf(Model);
        Model = models[(index + 1) % models.Count];
    }

    static string ApiKey()
    {
        if (keyLoaded) return cachedKey;
        keyLoaded = true;

        string source = "환경 변수";
        string key = Environment.GetEnvironmentVariable(KeyEnvVar);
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

    // ---------------------------------------------------------
    // 모델 목록
    // ---------------------------------------------------------

    // 사용 가능한 채팅 모델 목록을 받아 오고, 고른 모델이 없거나 목록에 없으면 자동으로 고른다
    public static IEnumerator LoadModels(Action<bool> onDone)
    {
        string key = ApiKey();
        if (string.IsNullOrEmpty(key))
        {
            LastError = "API 키가 없습니다.";
            onDone(false);
            yield break;
        }

        using (UnityWebRequest req = UnityWebRequest.Get(BaseUrl + "/models/?type=llm"))
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Authorization", "Bearer " + key);

            yield return req.SendWebRequest();

            string text = req.downloadHandler != null ? req.downloadHandler.text : "";

            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = ErrorMessage(text, req.error);
                Debug.LogWarning("[QuoridorHintLLM] 모델 목록 요청 실패 (" + req.responseCode + "): " + detail);
                LastError = Describe(req.responseCode, detail);
                onDone(false);
                yield break;
            }

            models.Clear();
            try
            {
                ModelList list = JsonUtility.FromJson<ModelList>(text);
                if (list != null && list.data != null)
                {
                    foreach (ModelInfo m in list.data)
                    {
                        if (m == null || string.IsNullOrEmpty(m.id)) continue;
                        if (!string.IsNullOrEmpty(m.type) && m.type != "llm") continue;
                        models.Add(m.id);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[QuoridorHintLLM] 모델 목록을 해석하지 못했습니다: " + e.Message);
            }

            if (models.Count == 0)
            {
                LastError = "이 키로 쓸 수 있는 채팅 모델이 없습니다.";
                onDone(false);
                yield break;
            }

            if (!models.Contains(Model)) Model = PickModel();
            LastError = "";
            onDone(true);
        }
    }

    static string PickModel()
    {
        foreach (string preferred in PreferredModels)
        {
            if (models.Contains(preferred)) return preferred;
        }
        foreach (string id in models)
        {
            if (id.StartsWith("claude", StringComparison.OrdinalIgnoreCase)) return id;
        }
        return models[0];
    }

    // ---------------------------------------------------------
    // 설명 요청
    // ---------------------------------------------------------

    // 성공하면 onDone(문장), 실패하면 onDone(null) (이유는 LastError)
    public static IEnumerator Explain(QuoridorHintFacts facts, Action<string> onDone)
    {
        return Ask(SystemPrompt, facts.ToPrompt(), MaxExplanationLength, onDone);
    }

    // 지시문과 질문을 그대로 보내고 답 문장을 받는다 (AI 코치의 복기 설명 등에서 같이 쓴다).
    // 성공하면 onDone(문장), 실패하면 onDone(null) (이유는 LastError)
    public static IEnumerator Ask(string systemPrompt, string userText, int maxLength, Action<string> onDone)
    {
        string key = ApiKey();
        if (string.IsNullOrEmpty(key))
        {
            LastError = "API 키가 없습니다.";
            onDone(null);
            yield break;
        }

        // 아직 모델을 고르지 않았으면 목록에서 고른다
        if (string.IsNullOrEmpty(Model))
        {
            bool loaded = false;
            yield return LoadModels(ok => loaded = ok);
            if (!loaded)
            {
                onDone(null);
                yield break;
            }
        }

        byte[] body = Encoding.UTF8.GetBytes(BuildBody(Model, systemPrompt, userText));

        using (UnityWebRequest req = new UnityWebRequest(BaseUrl + "/chat/completions/", UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", "Bearer " + key);

            yield return req.SendWebRequest();

            string text = req.downloadHandler != null ? req.downloadHandler.text : "";

            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = ErrorMessage(text, req.error);
                Debug.LogWarning("[QuoridorHintLLM] 설명 요청 실패 (" + req.responseCode + ", 모델 " + Model + "): " + detail);
                LastError = Describe(req.responseCode, detail);
                onDone(null);
                yield break;
            }

            string result = ExtractText(text, maxLength);
            LastError = (result == null) ? "응답에서 설명 문장을 찾지 못했습니다. (모델 " + Model + ")" : "";
            onDone(result);
        }
    }

    static string BuildBody(string model, string systemPrompt, string userText)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":").Append(Quote(model));
        sb.Append(",\"max_tokens\":").Append(MaxTokens);
        sb.Append(",\"messages\":[");
        sb.Append("{\"role\":\"system\",\"content\":").Append(Quote(systemPrompt)).Append("},");
        sb.Append("{\"role\":\"user\",\"content\":").Append(Quote(userText)).Append("}");
        sb.Append("]}");
        return sb.ToString();
    }

    // ---------------------------------------------------------
    // 응답 해석 (JsonUtility 는 모르는 필드를 무시한다)
    // ---------------------------------------------------------
#pragma warning disable 0649
    [Serializable] class ChatResponse { public Choice[] choices; }
    [Serializable] class Choice { public ChatMessage message; }
    [Serializable] class ChatMessage { public string content; }

    [Serializable] class ModelList { public ModelInfo[] data; }
    [Serializable] class ModelInfo { public string id; public string type; }

    // 게이트웨이 오류: {"detail":{"code":401,"message":"..."}}  /  OpenAI 형식: {"error":{"message":"..."}}
    [Serializable] class ErrorResponse { public ErrorBody detail; public ErrorBody error; }
    [Serializable] class ErrorBody { public string message; }
#pragma warning restore 0649

    static string ExtractText(string json, int maxLength)
    {
        ChatResponse res;
        try { res = JsonUtility.FromJson<ChatResponse>(json); }
        catch (Exception e)
        {
            Debug.LogWarning("[QuoridorHintLLM] 응답을 해석하지 못했습니다: " + e.Message);
            return null;
        }
        if (res == null || res.choices == null || res.choices.Length == 0) return null;

        ChatMessage message = res.choices[0] != null ? res.choices[0].message : null;
        if (message == null || string.IsNullOrEmpty(message.content)) return null;

        string text = message.content.Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length == 0) return null;
        if (text.Length > maxLength) text = text.Substring(0, maxLength) + "…";
        return text;
    }

    static string ErrorMessage(string json, string fallback)
    {
        try
        {
            ErrorResponse err = JsonUtility.FromJson<ErrorResponse>(json);
            if (err != null)
            {
                if (err.detail != null && !string.IsNullOrEmpty(err.detail.message)) return err.detail.message;
                if (err.error != null && !string.IsNullOrEmpty(err.error.message)) return err.error.message;
            }
        }
        catch (Exception) { }

        // 형식이 다른 오류 본문은 앞부분만 보여준다
        if (!string.IsNullOrEmpty(json) && json.TrimStart().StartsWith("{"))
            return json.Length > 200 ? json.Substring(0, 200) : json;
        return fallback;
    }

    // 자주 나오는 실패를 사람이 읽을 수 있는 말로 바꾼다
    static string Describe(long status, string detail)
    {
        switch (status)
        {
            case 0: return "서버에 연결하지 못했습니다. 인터넷 연결과 주소를 확인해 주세요. (" + detail + ")";
            case 401: return "API 키가 올바르지 않거나 비활성/만료 상태입니다. 키와 주소를 다시 확인해 주세요.";
            case 402: return "크레딧이 부족합니다. (" + detail + ")";
            case 403: return "이 키로는 요청할 권한이 없습니다. (" + detail + ")";
            case 404: return "주소나 모델을 찾을 수 없습니다. (" + detail + ")";
            case 429: return "요청이 너무 많거나 사용 한도를 넘었습니다. 잠시 뒤 다시 시도해 주세요.";
            default: return "오류 " + status + ": " + detail;
        }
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
}
