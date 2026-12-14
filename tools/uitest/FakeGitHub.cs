// A copy of the parts of GitHub the launcher reads, on 127.0.0.1: the releases API of a few test repositories and their
// files, with the behaviours a real connection can have (slow, cut halfway, server errors, the request limit). The
// launcher reaches it only when started with --uitest, which sends to this address what it would ask github.com.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UiTest
{
    sealed class FakeAsset
    {
        public string Name, Path;          // the file served
        public long Size;
        public string Sha256;
        public int BytesPerSecond;         // 0: as fast as the connection goes
        public long CutOnceAt = -1;        // the first transfer that reaches this offset is cut, as a dropped connection
        public long Sent;                  // bytes written to the sockets
        public static FakeAsset Of(string path, int bytesPerSecond = 0)
        {
            using (var s = File.OpenRead(path)) using (var sha = SHA256.Create())
                return new FakeAsset { Name = System.IO.Path.GetFileName(path), Path = path, Size = s.Length, BytesPerSecond = bytesPerSecond,
                    Sha256 = BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant() };
        }
    }

    sealed class FakeRelease
    {
        public string Tag, Title, Body = "Note della release di collaudo.";
        public bool Prerelease;
        public DateTime Published = DateTime.UtcNow;
        public List<FakeAsset> Assets = new List<FakeAsset>();
    }

    sealed class FakeRepo
    {
        public List<FakeRelease> Releases = new List<FakeRelease>();
        public int Status = 200;           // 500: server error; 403: request limit reached
        public int Reads;                  // API requests seen
    }

    sealed class FakeGitHub : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        public readonly ConcurrentDictionary<string, FakeRepo> Repos = new ConcurrentDictionary<string, FakeRepo>(StringComparer.OrdinalIgnoreCase);
        public readonly ConcurrentQueue<string> Requests = new ConcurrentQueue<string>();
        public string Origin => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";

        public FakeGitHub()
        {
            listener.Start();
            Task.Run(Accept);
        }

        public FakeRepo Repo(string name) => Repos.GetOrAdd(name, _ => new FakeRepo());

        async Task Accept()
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (Exception) { return; }
                _ = Task.Run(() => Serve(c));
            }
        }

        void Serve(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.NoDelay = true;
                    var s = c.GetStream();
                    var head = ReadHead(s);
                    if (head == null) return;
                    var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    var parts = lines[0].Split(' ');
                    if (parts.Length < 2 || parts[0] != "GET") { Reply(s, 405, "text/plain", Encoding.ASCII.GetBytes("solo GET")); return; }
                    var target = parts[1];
                    long from = 0;
                    foreach (var l in lines.Skip(1))
                        if (l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        {
                            var v = l.Substring(6).Trim();
                            if (v.StartsWith("bytes=") && v.EndsWith("-")) long.TryParse(v.Substring(6, v.Length - 7), out from);
                        }
                    Requests.Enqueue(target + (from > 0 ? " Range " + from : ""));
                    Route(s, target, from);
                }
                catch (IOException) { }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            }
        }

        static string ReadHead(Stream s)
        {
            var buf = new List<byte>(); int b;
            while ((b = s.ReadByte()) >= 0)
            {
                buf.Add((byte)b);
                int n = buf.Count;
                if (n >= 4 && buf[n - 4] == '\r' && buf[n - 3] == '\n' && buf[n - 2] == '\r' && buf[n - 1] == '\n') return Encoding.ASCII.GetString(buf.ToArray(), 0, n - 4);
                if (n > 16384) return null;
            }
            return null;
        }

        void Route(NetworkStream s, string target, long from)
        {
            var path = target.Split('?')[0];
            var seg = path.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
            // api.github.com/repos/<owner>/<repo>/releases
            if (seg.Length == 5 && seg[0] == "api.github.com" && seg[1] == "repos" && seg[4] == "releases")
            {
                if (!Repos.TryGetValue(seg[2] + "/" + seg[3], out var repo)) { Reply(s, 404, "application/json", Encoding.UTF8.GetBytes("{\"message\":\"Not Found\"}")); return; }
                Interlocked.Increment(ref repo.Reads);
                if (repo.Status == 403)
                {
                    var reset = DateTimeOffset.UtcNow.AddMinutes(37).ToUnixTimeSeconds();
                    Reply(s, 403, "application/json", Encoding.UTF8.GetBytes("{\"message\":\"API rate limit exceeded\"}"),
                        "X-RateLimit-Limit: 60\r\nX-RateLimit-Remaining: 0\r\nX-RateLimit-Reset: " + reset + "\r\n");
                    return;
                }
                if (repo.Status != 200) { Reply(s, repo.Status, "application/json", Encoding.UTF8.GetBytes("{\"message\":\"Server Error\"}")); return; }
                Reply(s, 200, "application/json", Encoding.UTF8.GetBytes(Json(seg[2] + "/" + seg[3], repo)));
                return;
            }
            // github.com/<owner>/<repo>/releases/download/<tag>/<file>
            if (seg.Length == 7 && seg[0] == "github.com" && seg[3] == "releases" && seg[4] == "download"
                && Repos.TryGetValue(seg[1] + "/" + seg[2], out var r2))
            {
                var asset = r2.Releases.Where(x => x.Tag == seg[5]).SelectMany(x => x.Assets).FirstOrDefault(a => a.Name == seg[6]);
                if (asset != null) { Send(s, asset, from); return; }
            }
            Reply(s, 404, "text/plain", Encoding.ASCII.GetBytes("Not Found"));
        }

        static string Esc(string v) => "\"" + (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

        static string Json(string repo, FakeRepo r)
        {
            var sb = new StringBuilder("[");
            foreach (var rel in r.Releases.OrderByDescending(x => x.Published))
            {
                if (sb.Length > 1) sb.Append(',');
                sb.Append("{\"tag_name\":").Append(Esc(rel.Tag)).Append(",\"name\":").Append(Esc(rel.Title ?? rel.Tag)).Append(",\"body\":").Append(Esc(rel.Body))
                  .Append(",\"draft\":false,\"prerelease\":").Append(rel.Prerelease ? "true" : "false")
                  .Append(",\"published_at\":").Append(Esc(rel.Published.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)))
                  .Append(",\"html_url\":").Append(Esc("https://github.com/" + repo + "/releases/tag/" + rel.Tag)).Append(",\"assets\":[");
                bool first = true;
                foreach (var a in rel.Assets)
                {
                    if (!first) sb.Append(','); first = false;
                    sb.Append("{\"name\":").Append(Esc(a.Name)).Append(",\"size\":").Append(a.Size)
                      .Append(",\"browser_download_url\":").Append(Esc("https://github.com/" + repo + "/releases/download/" + Uri.EscapeDataString(rel.Tag) + "/" + Uri.EscapeDataString(a.Name)))
                      .Append(",\"digest\":").Append(Esc("sha256:" + a.Sha256)).Append('}');
                }
                sb.Append("]}");
            }
            return sb.Append(']').ToString();
        }

        static void Reply(Stream s, int code, string type, byte[] body, string extra = "")
        {
            var head = "HTTP/1.1 " + code + " " + (code == 200 ? "OK" : code == 404 ? "Not Found" : code == 403 ? "Forbidden" : "Error") + "\r\nContent-Type: " + type +
                "\r\nContent-Length: " + body.Length + "\r\n" + extra + "Connection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length); s.Write(body, 0, body.Length); s.Flush();
        }

        void Send(NetworkStream s, FakeAsset a, long from)
        {
            if (from >= a.Size) { Reply(s, 416, "text/plain", new byte[0], "Content-Range: bytes */" + a.Size + "\r\n"); return; }
            var head = from > 0
                ? "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + from + "-" + (a.Size - 1) + "/" + a.Size + "\r\n"
                : "HTTP/1.1 200 OK\r\n";
            head += "Content-Type: application/zip\r\nAccept-Ranges: bytes\r\nContent-Length: " + (a.Size - from) + "\r\nConnection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head); s.Write(h, 0, h.Length);
            using (var f = File.OpenRead(a.Path))
            {
                f.Position = from;
                var buf = new byte[16384]; long pos = from; var clock = System.Diagnostics.Stopwatch.StartNew(); long sentHere = 0;
                int n;
                while ((n = f.Read(buf, 0, buf.Length)) > 0)
                {
                    if (a.CutOnceAt >= 0 && pos + n >= a.CutOnceAt)
                    {
                        int part = (int)Math.Max(0, a.CutOnceAt - pos);
                        if (part > 0) { s.Write(buf, 0, part); Interlocked.Add(ref a.Sent, part); }
                        a.CutOnceAt = -1;
                        s.Flush();
                        throw new IOException("connessione interrotta dal collaudo");
                    }
                    s.Write(buf, 0, n); pos += n; sentHere += n; Interlocked.Add(ref a.Sent, n);
                    if (a.BytesPerSecond > 0)
                    {
                        var due = sentHere * 1000.0 / a.BytesPerSecond - clock.ElapsedMilliseconds;
                        if (due > 1) Thread.Sleep((int)due);
                    }
                }
            }
        }

        public void Dispose() { stop.Cancel(); try { listener.Stop(); } catch { } }
    }
}
