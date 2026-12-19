using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace Pulselet
{
    internal sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) {}
    }

    internal static class Cli
    {
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string Npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm");

        static IEnumerable<string> Binaries(Provider p)
        {
            string name = p == Provider.Antigravity ? "agy" : p.ToString().ToLowerInvariant();
            string exe = name + ".exe";
            yield return Path.Combine(Home, ".local", "bin", exe);
            yield return Path.Combine(Local, name, "bin", exe);
            // npm's .cmd wrapper is unnecessary when the package contains its native Windows binary.
            if (p == Provider.Codex)
            {
                foreach (string arch in new[] { "x64", "arm64" })
                {
                    string triple = arch == "x64" ? "x86_64-pc-windows-msvc" : "aarch64-pc-windows-msvc";
                    string root = Path.Combine(Npm, "node_modules", "@openai", "codex");
                    foreach (string folder in new[] { Path.Combine(root, "node_modules", "@openai", "codex-win32-" + arch), root })
                    foreach (string sub in new[] { "bin", "codex" })
                        yield return Path.Combine(folder, "vendor", triple, sub, exe);
                }
            }
            foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                string dir = entry.Trim().Trim('"');
                if (dir.Length > 3 && dir[1] == ':' && dir[2] == '\\' && dir.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                    yield return Path.Combine(dir, exe);
            }
        }

        // Use an isolated stdio conversation with the provider's own installed CLI.
        // No prompt messages, token files, exported browser sessions or shell interpretation.
        public static List<Meter> Read(Provider p, CancellationToken stop)
        {
            string file = Binaries(p).FirstOrDefault(File.Exists);
            if (file == null) return new List<Meter>();
            string args = p == Provider.Antigravity ? "usage --json" : p == Provider.Codex ? "app-server --stdio" :
                "-p --input-format stream-json --output-format stream-json --verbose --no-session-persistence --safe-mode --strict-mcp-config --tools \"\"";
            var start = new ProcessStartInfo(file, args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            };
            using (var job = new Process { StartInfo = start })
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                stop.ThrowIfCancellationRequested();
                if (!job.Start()) throw new UsageException("Could not start CLI");
                Action kill = () => { try { if (!job.HasExited) job.Kill(); } catch { } };
                using (timer.Token.Register(kill))
                {
                    timer.CancelAfter(TimeSpan.FromSeconds(25));
                    try
                    {
                        job.BeginErrorReadLine();
                        List<Meter> meters;
                        switch (p)
                        {
                            case Provider.Claude:
                                Send(job, @"{""type"":""control_request"",""request_id"":""init"",""request"":{""subtype"":""initialize""}}");
                                WaitFor(job, "init", true);
                                Send(job, @"{""type"":""control_request"",""request_id"":""quota"",""request"":{""subtype"":""get_usage"",""skip_behaviors"":true}}");
                                meters = Quota.Subscribed(p, WaitFor(job, "quota", true));
                                break;
                            case Provider.Codex:
                                Send(job, @"{""method"":""initialize"",""id"":""init"",""params"":{""clientInfo"":{""name"":""pulselet"",""title"":""Pulselet"",""version"":""1.0""}}}");
                                WaitFor(job, "init", false);
                                Send(job, @"{""method"":""initialized"",""params"":{}}");
                                Send(job, @"{""method"":""account/rateLimits/read"",""id"":""quota"",""params"":{}}");
                                var quota = WaitFor(job, "quota", false);
                                string plan = null;
                                if (Quota.CodexPlan(quota)==null) {
                                    Send(job, @"{""method"":""account/read"",""id"":""plan"",""params"":{""refreshToken"":false}}");
                                    plan = WaitFor(job,"plan",false).Part("account").Str("planType");
                                }
                                meters = Quota.Subscribed(p, quota, plan);
                                break;
                            default:
                                job.StandardInput.Close();
                                meters = Quota.Subscribed(p,Quota.Json(job.StandardOutput.ReadToEnd()));
                                break;
                        }
                        return meters;
                    }
                    catch (Exception) when (timer.IsCancellationRequested)
                    {
                        throw new UsageException("Request timed out");
                    }
                    finally
                    {
                        try {
                            if (p != Provider.Antigravity) job.StandardInput.Close();
                            if (!job.HasExited) _ = job.StandardOutput.ReadToEndAsync();
                        } catch (InvalidOperationException) { } catch (IOException) { }
                        if (!job.WaitForExit(2000)) kill();
                    }
                }
            }
        }

        static void Send(Process job, string json)
        {
            // Use UTF-8 without a BOM even when the Windows console uses a legacy encoding.
            var bytes = Encoding.UTF8.GetBytes(json + "\n");
            job.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            job.StandardInput.BaseStream.Flush();
        }
        static Map WaitFor(Process job, string id, bool claude)
        {
            string line;
            while ((line = job.StandardOutput.ReadLine()) != null)
            {
                if (!line.StartsWith("{")) continue;
                Map obj = Quota.Json(line);
                Map envelope = claude ? obj.Part("response") : obj;
                if (envelope.Str(claude ? "request_id" : "id") != id) continue;
                if (envelope.Field("error") != null || envelope.Str("subtype") == "error")
                    throw new UsageException("CLI error · check sign-in or update");
                return envelope.Part(claude ? "response" : "result");
            }
            throw new UsageException("CLI closed · check sign-in or update");
        }
    }
}
