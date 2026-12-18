using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using SturgeonGame.Core;

namespace SturgeonGame.EditorTools.MapTool
{
    /// <summary>ai_sturgeon의 app.py(웹 편집기 서버)에 붙는다. 웹 화면이 부르는 주소를 그대로 부른다.
    /// GET /api/basic(기본 샘플), GET /api/ai(AI 챗 준비 상태), POST /api/sample(이미지+lvl → 샘플), POST /api/generate(맵 만들기), POST /api/chat(말 → 파라미터).</summary>
    public static class MapServer
    {
        public const string DefaultUrl = "http://127.0.0.1:8765";
        public const string NotRunning = "서버에 연결할 수 없습니다. ai_sturgeon 폴더에서 python app.py를 실행했는지, 주소와 포트가 맞는지 확인해 주세요.";

        // 맵 만들기는 서버에서 최대 60초 + 다양하게 만들기 25초, 챗은 120초까지 걸린다
        static readonly HttpClient client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(240) };

        public sealed class Reply
        {
            public bool Ok;
            public int Status;
            public Dictionary<string, object> Data;
            public string Error;
            public double Seconds;
            internal bool Retry;
        }

        public static Task<Reply> Get(string baseUrl, string path) => Send(baseUrl, path, null);

        public static Task<Reply> Post(string baseUrl, string path, object body) => Send(baseUrl, path, MiniJson.Serialize(body));

        static async Task<Reply> Send(string baseUrl, string path, string json)
        {
            var began = DateTime.UtcNow;
            var reply = await SendOnce(baseUrl, path, json);
            // 앞 작업이 막 끝난 순간(서버가 아직 정리 중)에는 409나 끊긴 응답이 올 수 있다. 한 번만 잠깐 기다렸다 다시 보낸다
            if (reply.Status == 409 || reply.Retry)
            {
                await Task.Delay(700);
                reply = await SendOnce(baseUrl, path, json);
            }
            reply.Seconds = (DateTime.UtcNow - began).TotalSeconds;
            return reply;
        }

        static async Task<Reply> SendOnce(string baseUrl, string path, string json)
        {
            var reply = new Reply();
            try
            {
                string url = (baseUrl ?? DefaultUrl).Trim().TrimEnd('/') + path;
                using (var request = new HttpRequestMessage(json == null ? HttpMethod.Get : HttpMethod.Post, url))
                {
                    request.Headers.ConnectionClose = true;     // app.py는 HTTP/1.0 서버라 요청마다 연결을 닫는다. 닫힌 연결을 다시 쓰지 않게 한다
                    if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    using (var response = await client.SendAsync(request).ConfigureAwait(false))
                    {
                        reply.Status = (int)response.StatusCode;
                        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        reply.Data = SafeParse(text);
                        reply.Ok = response.IsSuccessStatusCode && reply.Data != null;
                        if (!reply.Ok)
                            reply.Error = reply.Data != null && reply.Data.TryGetValue("error", out var error) && error is string message
                                ? message
                                : $"서버가 {(int)response.StatusCode} 오류를 돌려줬습니다.";
                    }
                }
            }
            catch (TaskCanceledException)
            {
                reply.Error = "서버가 너무 오래 답하지 않았습니다. 조건을 줄이거나 다시 시도해 주세요.";
            }
            catch (HttpRequestException)
            {
                reply.Error = NotRunning;
                reply.Retry = true;
            }
            catch (UriFormatException)
            {
                reply.Error = "서버 주소가 올바르지 않습니다. 예: " + DefaultUrl;
            }
            catch (Exception err)
            {
                reply.Error = "서버와 주고받다가 오류가 났습니다: " + err.Message;
            }
            return reply;
        }

        static Dictionary<string, object> SafeParse(string text)
        {
            try { return MiniJson.Parse(text) as Dictionary<string, object>; }
            catch (Exception) { return null; }
        }
    }
}
