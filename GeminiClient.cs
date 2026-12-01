using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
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
            _httpClient.Timeout = TimeSpan.FromSeconds(60);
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

            string url = string.Format(
                "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent",
                Uri.EscapeDataString(cleanModel));

            string base64Audio = Convert.ToBase64String(wavBytes);

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                {
                    "contents", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            {
                                "parts", new object[]
                                {
                                    new Dictionary<string, object>
                                    {
                                        { "text", string.IsNullOrWhiteSpace(prompt) ? AppSettings.DefaultPrompt : prompt }
                                    },
                                    new Dictionary<string, object>
                                    {
                                        {
                                            "inlineData", new Dictionary<string, object>
                                            {
                                                { "mimeType", "audio/wav" },
                                                { "data", base64Audio }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                },
                {
                    "generationConfig", new Dictionary<string, object>
                    {
                        { "temperature", 0.0 }
                    }
                }
            };

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            string jsonBody = serializer.Serialize(payload);

            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url))
            {
                request.Headers.Add("x-goog-api-key", apiKey.Trim());
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                using (HttpResponseMessage response = await _httpClient.SendAsync(request).ConfigureAwait(false))
                {
                    string responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        string detail = ExtractApiErrorMessage(responseText);
                        throw new InvalidOperationException(BuildFriendlyError((int)response.StatusCode, detail));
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

                                // Filter to Gemini generation models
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

                // Skip internal reasoning/thought parts on thinking-capable Gemini models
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
