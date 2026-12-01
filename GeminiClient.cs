using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace GeminiVoiceType
{
    public class GeminiClient
    {
        private static readonly HttpClient _httpClient;

        static GeminiClient()
        {
            try
            {
                // Enable TLS 1.2 (3072) and TLS 1.3 (12288) if supported by OS
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }

            _httpClient = new HttpClient();
            // Per-attempt timeout is enforced via CancellationTokenSource (15s + retry)
            _httpClient.Timeout = TimeSpan.FromSeconds(45);
        }

        public static async Task<string> TranscribeWavAsync(
            string apiKey,
            string model,
            string prompt,
            byte[] wavBytes)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Не указан Gemini API ключ. Откройте настройки программы в трее.");
            }

            string cleanModel = (model ?? AppSettings.DefaultModel).Trim();
            if (cleanModel.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
            {
                cleanModel = cleanModel.Substring("models/".Length);
            }

            string instruction = string.IsNullOrWhiteSpace(prompt) ? AppSettings.DefaultPrompt : prompt.Trim();
            string base64Audio = Convert.ToBase64String(wavBytes);

            bool includeThinkingConfig = true;
            Exception lastException = null;

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                Stopwatch sw = Stopwatch.StartNew();
                try
                {
                    string result = await SendTranscribeAttemptAsync(
                        apiKey.Trim(),
                        cleanModel,
                        instruction,
                        base64Audio,
                        includeThinkingConfig,
                        TimeSpan.FromSeconds(18)).ConfigureAwait(false);

                    sw.Stop();
                    AppLogger.Log(string.Format("Gemini responded in {0} ms (attempt {1}).", sw.ElapsedMilliseconds, attempt));
                    return result;
                }
                catch (TaskCanceledException)
                {
                    sw.Stop();
                    AppLogger.Log(string.Format("Gemini attempt {0} timed out after {1} ms.", attempt, sw.ElapsedMilliseconds));
                    lastException = new TimeoutException("Gemini слишком долго отвечал (таймаут). Попробуйте ещё раз.");
                }
                catch (ThinkingConfigUnsupportedException ex)
                {
                    sw.Stop();
                    AppLogger.Log("Model rejected thinkingConfig, retrying without it: " + ex.Message);
                    includeThinkingConfig = false;
                    lastException = ex;
                }
                catch (TransientApiException ex)
                {
                    sw.Stop();
                    AppLogger.Log(string.Format("Transient Gemini error on attempt {0} ({1} ms): {2}", attempt, sw.ElapsedMilliseconds, ex.Message));
                    lastException = ex;
                }
            }

            throw lastException ?? new InvalidOperationException("Не удалось получить ответ от Gemini API.");
        }

        private class ThinkingConfigUnsupportedException : Exception
        {
            public ThinkingConfigUnsupportedException(string message) : base(message) { }
        }

        private class TransientApiException : Exception
        {
            public TransientApiException(string message) : base(message) { }
        }

        private static async Task<string> SendTranscribeAttemptAsync(
            string apiKey,
            string cleanModel,
            string instruction,
            string base64Audio,
            bool includeThinkingConfig,
            TimeSpan timeout)
        {
            string url = string.Format(
                "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent",
                Uri.EscapeDataString(cleanModel));

            Dictionary<string, object> genConfig = new Dictionary<string, object>
            {
                { "temperature", 0.0 },
                { "maxOutputTokens", 2048 }
            };

            if (includeThinkingConfig)
            {
                if (cleanModel.IndexOf("gemini-3", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleanModel.IndexOf("gemini-4", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    genConfig["thinkingConfig"] = new Dictionary<string, object>
                    {
                        { "thinkingLevel", "minimal" }
                    };
                }
                else if (cleanModel.IndexOf("gemini-2.5", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    genConfig["thinkingConfig"] = new Dictionary<string, object>
                    {
                        { "thinkingBudget", 0 }
                    };
                }
            }

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                {
                    "systemInstruction", new Dictionary<string, object>
                    {
                        {
                            "parts", new object[]
                            {
                                new Dictionary<string, object>
                                {
                                    { "text", instruction }
                                }
                            }
                        }
                    }
                },
                {
                    "contents", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "role", "user" },
                            {
                                "parts", new object[]
                                {
                                    new Dictionary<string, object>
                                    {
                                        {
                                            "inlineData", new Dictionary<string, object>
                                            {
                                                { "mimeType", "audio/wav" },
                                                { "data", base64Audio }
                                            }
                                        }
                                    },
                                    new Dictionary<string, object>
                                    {
                                        { "text", "Выполни инструкцию для этого аудио." }
                                    }
                                }
                            }
                        }
                    }
                },
                { "generationConfig", genConfig }
            };

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            string jsonBody = serializer.Serialize(payload);

            using (CancellationTokenSource cts = new CancellationTokenSource(timeout))
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url))
            {
                request.Headers.Add("x-goog-api-key", apiKey);
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                using (HttpResponseMessage response = await _httpClient.SendAsync(request, cts.Token).ConfigureAwait(false))
                {
                    string responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        int code = (int)response.StatusCode;
                        string detail = ExtractApiErrorMessage(responseText);

                        if (code == 400 && includeThinkingConfig &&
                            detail.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            throw new ThinkingConfigUnsupportedException(detail);
                        }

                        if (code >= 500 || code == 408)
                        {
                            throw new TransientApiException(BuildFriendlyError(code, detail));
                        }

                        throw new InvalidOperationException(BuildFriendlyError(code, detail));
                    }

                    return ExtractTranscriptText(responseText);
                }
            }
        }

        public static async Task<List<string>> ListAvailableModelsAsync(string apiKey)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Сначала введите API ключ.");
            }

            string url = "https://generativelanguage.googleapis.com/v1beta/models?pageSize=100";

            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Add("x-goog-api-key", apiKey.Trim());

                using (HttpResponseMessage response = await _httpClient.SendAsync(request).ConfigureAwait(false))
                {
                    string responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        string detail = ExtractApiErrorMessage(responseText);
                        throw new InvalidOperationException(BuildFriendlyError((int)response.StatusCode, detail));
                    }

                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = int.MaxValue;
                    Dictionary<string, object> root = serializer.DeserializeObject(responseText) as Dictionary<string, object>;
                    List<string> result = new List<string>();

                    if (root != null && root.ContainsKey("models"))
                    {
                        object[] models = root["models"] as object[];
                        if (models != null)
                        {
                            foreach (object item in models)
                            {
                                Dictionary<string, object> m = item as Dictionary<string, object>;
                                if (m == null || !m.ContainsKey("name")) continue;

                                string name = Convert.ToString(m["name"]);
                                if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                                {
                                    name = name.Substring("models/".Length);
                                }

                                if (name.IndexOf("gemini", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                if (!SupportsGenerateContent(m)) continue;

                                result.Add(name);
                            }
                        }
                    }

                    result.Sort(StringComparer.OrdinalIgnoreCase);
                    return result;
                }
            }
        }

        private static bool SupportsGenerateContent(Dictionary<string, object> modelObj)
        {
            if (!modelObj.ContainsKey("supportedGenerationMethods")) return true;
            object[] methods = modelObj["supportedGenerationMethods"] as object[];
            if (methods == null) return true;

            foreach (object method in methods)
            {
                if (string.Equals(Convert.ToString(method), "generateContent", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ExtractTranscriptText(string json)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("candidates"))
            {
                return "";
            }

            object[] candidates = root["candidates"] as object[];
            if (candidates == null || candidates.Length == 0)
            {
                return "";
            }

            Dictionary<string, object> firstCandidate = candidates[0] as Dictionary<string, object>;
            if (firstCandidate == null || !firstCandidate.ContainsKey("content"))
            {
                return "";
            }

            if (firstCandidate.ContainsKey("finishReason"))
            {
                string reason = Convert.ToString(firstCandidate["finishReason"]);
                if (!string.Equals(reason, "STOP", StringComparison.OrdinalIgnoreCase))
                {
                    AppLogger.Log("Gemini finishReason=" + reason);
                }
            }

            Dictionary<string, object> content = firstCandidate["content"] as Dictionary<string, object>;
            if (content == null || !content.ContainsKey("parts"))
            {
                return "";
            }

            object[] parts = content["parts"] as object[];
            if (parts == null)
            {
                return "";
            }

            StringBuilder sb = new StringBuilder();
            foreach (object partObj in parts)
            {
                Dictionary<string, object> part = partObj as Dictionary<string, object>;
                if (part == null) continue;

                if (part.ContainsKey("thought"))
                {
                    bool isThought;
                    if (bool.TryParse(Convert.ToString(part["thought"]), out isThought) && isThought)
                    {
                        continue;
                    }
                }

                if (part.ContainsKey("text") && part["text"] != null)
                {
                    sb.Append(Convert.ToString(part["text"]));
                }
            }

            return sb.ToString().Trim();
        }

        private static string ExtractApiErrorMessage(string json)
        {
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root != null && root.ContainsKey("error"))
                {
                    Dictionary<string, object> err = root["error"] as Dictionary<string, object>;
                    if (err != null && err.ContainsKey("message"))
                    {
                        return Convert.ToString(err["message"]);
                    }
                }
            }
            catch
            {
                // Ignore parse failure
            }

            if (string.IsNullOrWhiteSpace(json)) return "";
            return json.Length > 200 ? json.Substring(0, 200) : json;
        }

        private static string BuildFriendlyError(int statusCode, string detail)
        {
            switch (statusCode)
            {
                case 400:
                    return "Ошибка запроса к Gemini API (400): " + detail;
                case 401:
                case 403:
                    return "Доступ запрещён (HTTP " + statusCode + "). Проверьте API ключ или регион/VPN. " + detail;
                case 404:
                    return "Модель не найдена (404). Выберите другую модель в настройках. " + detail;
                case 429:
                    return "Превышен лимит запросов Gemini API (429). Подождите немного или проверьте квоту. " + detail;
                default:
                    return string.Format("Ошибка Gemini API (HTTP {0}): {1}", statusCode, detail);
            }
        }
    }
}
