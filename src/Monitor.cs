using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Pulselet
{
    internal sealed class Feed
    {
        public readonly Provider Provider;
        public List<Meter> Meters = new List<Meter>();
        public string Selected, Problem;
        public DateTimeOffset LastRead, LastAttempt, NextTry;
        public bool Busy;
        public int Failures;
        public long Activity;
        public Feed(Provider p) { Provider = p; }
        public bool Visible => Meters.Count>0;
        public Meter Main => Meters.FirstOrDefault(m => m.Key == Selected) ?? Meters.FirstOrDefault();
        public bool Stale => !string.IsNullOrEmpty(Problem) || (Main != null && (Main.Expired || (DateTimeOffset.UtcNow - LastRead).TotalMinutes >= 6));
        public string Age
        {
            get {
                if (LastRead == default) return "No reading";
                TimeSpan dt = DateTimeOffset.UtcNow - LastRead;
                if (dt.TotalSeconds < 10) return "just now";
                if (dt.TotalMinutes < 1) return (int)dt.TotalSeconds + "s ago";
                if (dt.TotalHours < 1) return (int)dt.TotalMinutes + "m ago";
                return (int)dt.TotalHours + "h ago";
            }
        }
    }

    internal sealed class Monitor : IDisposable
    {
        readonly CancellationTokenSource closed = new CancellationTokenSource();
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        public readonly Feed[] Feeds = { new Feed(Provider.Claude),new Feed(Provider.Codex),new Feed(Provider.Antigravity) };
        public bool Expanded;
        public event Action Changed;

        public void Start()
        {
            // Watch only modification notifications. No session files are opened.
            var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Watch(0, Path.Combine(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(user, ".claude"), "projects"), "*.jsonl");
            Watch(1, Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(user, ".codex"), "sessions"), "*.jsonl");
            foreach (string client in new[] { "antigravity-cli","antigravity","antigravity-ide" })
                Watch(2, Path.Combine(user, ".gemini", client, "conversations"), "*");
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += (s,e) => Tick();
            timer.Start();
            Tick();
        }

        void Watch(int index, string path, string mask)
        {
            if (!Directory.Exists(path)) return;
            try
            {
                var watcher = new FileSystemWatcher(path, mask) {
                    IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
                };
                watchers.Add(watcher);
                FileSystemEventHandler notify = (s,e) => Interlocked.Exchange(ref Feeds[index].Activity, DateTime.UtcNow.Ticks);
                watcher.Changed += notify;
                watcher.Created += notify;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
        }

        public void Tick(bool manual = false, int only = -1)
        {
            var now = DateTimeOffset.UtcNow;
            for (int i = 0; i < Feeds.Length; i++)
            {
                var feed = Feeds[i];
                if (feed.Busy || (only >= 0 && only != i)) continue;
                bool changed = Interlocked.Read(ref feed.Activity) > feed.LastAttempt.UtcTicks;
                double age = (now - feed.LastAttempt).TotalSeconds;
                bool expired = feed.Meters.Any(m => m.Expired);
                // Limit bursts while typing. Expiration triggers one early check, then normal polling.
                bool justExpired = expired && feed.Meters.Any(m => m.Expired && m.Reset > feed.LastAttempt);
                if (manual ? age < 8 :
                    (now < feed.NextTry || (!justExpired && age < (changed || (Expanded && feed.Visible) || expired ? 30 : 180)))) continue;
                Read(feed);
            }
            Changed?.Invoke();
        }

        async void Read(Feed feed)
        {
            feed.Busy = true;
            feed.LastAttempt = DateTimeOffset.UtcNow;
            try
            {
                var values = await Task.Run(() => Cli.Read(feed.Provider, closed.Token));
                feed.Meters = values;
                feed.LastRead = DateTimeOffset.UtcNow;
                feed.Problem = null;
                feed.Failures = 0;
                feed.NextTry = feed.LastAttempt.AddSeconds(8);
            }
            catch (Exception e)
            {
                if (closed.IsCancellationRequested) return;
                // A failed read can mean the account was signed out. Never retain its old quota on screen.
                feed.Meters.Clear();
                feed.Problem = (e as UsageException)?.Message ?? "Could not read quota · retry";
                feed.Failures++;
                feed.NextTry = DateTimeOffset.UtcNow.AddSeconds(Math.Min(300, 30 * Math.Pow(2, Math.Min(4, feed.Failures-1))));
            }
            finally
            {
                feed.Busy = false;
                if (!closed.IsCancellationRequested) Changed?.Invoke();
            }
        }

        public void Dispose()
        {
            timer.Stop();
            foreach (var w in watchers) w.Dispose();
            closed.Cancel();
        }
    }
}
