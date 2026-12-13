using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using GimzzyLauncher.SelfUpdate;
using Xunit;

namespace Launcher.Tests
{
    // Answers from a script, one response per request, and keeps the Range each request asked for.
    sealed class ScriptedServer : HttpMessageHandler
    {
        public readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> Next = new Queue<Func<HttpRequestMessage, HttpResponseMessage>>();
        public readonly List<long?> Ranges = new List<long?>();
        public int Count;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Count++;
            Ranges.Add(req.Headers.Range?.Ranges.First().From);
            return Task.FromResult(Next.Count > 0 ? Next.Dequeue()(req) : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        public static HttpResponseMessage Status(int code, params (string, string)[] headers)
        {
            var r = new HttpResponseMessage((HttpStatusCode)code) { Content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("{\"message\":\"error page\"}")) };
            foreach (var (n, v) in headers) r.Headers.TryAddWithoutValidation(n, v);
            return r;
        }

        public static Func<HttpRequestMessage, HttpResponseMessage> Serve(byte[] file) => req =>
        {
            long from = req.Headers.Range?.Ranges.First().From ?? 0;
            var body = file.Skip((int)from).ToArray();
            var r = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            r.Content.Headers.ContentLength = body.Length;
            return r;
        };
    }

    public class NetworkTests
    {
        const string Url = "https://api.github.com/repos/autore/port/releases?per_page=20";
        const string File = "https://github.com/autore/port/releases/download/v1/port.zip";

        static Http Client(ScriptedServer s) => new Http(new UpdateSource { Hosts = new[] { "api.github.com", "github.com" } }, s) { Backoff = i => TimeSpan.Zero, Attempts = 4 };

        [Fact]
        public async Task GitHub_rate_limit_is_told_with_its_time_and_not_retried()
        {
            var s = new ScriptedServer();
            var reset = DateTimeOffset.UtcNow.AddMinutes(37);
            s.Next.Enqueue(_ => ScriptedServer.Status(403, ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", reset.ToUnixTimeSeconds().ToString())));
            using (var http = Client(s))
            {
                var e = await Assert.ThrowsAsync<UpdateException>(() => http.GetSmall(Url, 1 << 20, CancellationToken.None));
                Assert.Equal(UpdateProblem.Busy, e.Kind);
                Assert.Contains("limite di richieste", e.Message);
                Assert.Contains(reset.LocalDateTime.ToString("HH:mm"), e.Message);
            }
            Assert.Equal(1, s.Count);
        }

        [Fact]
        public async Task Secondary_limit_with_retry_after_is_told_too()
        {
            var s = new ScriptedServer();
            s.Next.Enqueue(_ => ScriptedServer.Status(429, ("Retry-After", "120")));
            using (var http = Client(s))
                Assert.Equal(UpdateProblem.Busy, (await Assert.ThrowsAsync<UpdateException>(() => http.GetSmall(Url, 1 << 20, CancellationToken.None))).Kind);
            Assert.Equal(1, s.Count);
        }

        [Fact]
        public async Task A_forbidden_answer_that_is_not_the_limit_is_retried_then_reported_as_network()
        {
            var s = new ScriptedServer();
            for (int i = 0; i < 4; i++) s.Next.Enqueue(_ => ScriptedServer.Status(403));
            using (var http = Client(s))
                Assert.Equal(UpdateProblem.Network, (await Assert.ThrowsAsync<UpdateException>(() => http.GetSmall(Url, 1 << 20, CancellationToken.None))).Kind);
            Assert.Equal(4, s.Count);
        }

        [Fact]
        public async Task A_server_error_while_resuming_keeps_the_part_and_resumes_on_the_next_attempt()
        {
            var data = new byte[300000]; new Random(5).NextBytes(data);
            var dir = Path.Combine(Path.GetTempPath(), "gimzzy-net-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                var target = Path.Combine(dir, "port.zip");
                System.IO.File.WriteAllBytes(target + ".part", data.Take(120000).ToArray());
                var s = new ScriptedServer();
                s.Next.Enqueue(_ => ScriptedServer.Status(503));
                s.Next.Enqueue(ScriptedServer.Serve(data));
                using (var http = Client(s))
                    await http.Download(File, target, data.Length, null, CancellationToken.None);
                Assert.Equal(new long?[] { 120000, 120000 }, s.Ranges);
                Assert.Equal(data, System.IO.File.ReadAllBytes(target + ".part"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public async Task A_part_the_server_cannot_resume_is_dropped_and_the_file_downloaded_again()
        {
            var data = new byte[200000]; new Random(6).NextBytes(data);
            var dir = Path.Combine(Path.GetTempPath(), "gimzzy-net-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                var target = Path.Combine(dir, "port.zip");
                System.IO.File.WriteAllBytes(target + ".part", new byte[5000]);
                var s = new ScriptedServer();
                s.Next.Enqueue(_ => ScriptedServer.Status(416));
                s.Next.Enqueue(ScriptedServer.Serve(data));
                using (var http = Client(s))
                    await http.Download(File, target, data.Length, null, CancellationToken.None);
                Assert.Equal(new long?[] { 5000, null }, s.Ranges);
                Assert.Equal(data, System.IO.File.ReadAllBytes(target + ".part"));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
