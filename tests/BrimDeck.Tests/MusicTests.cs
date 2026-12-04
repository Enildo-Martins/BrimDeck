using System.Net;
using BrimDeck.Core;

internal static class MusicTests
{
    public static async Task Run(Action<string, bool> check)
    {
        await MediaRoutingTests.Run(check);
        MediaSeekPreviewTests.Run(check);
        MediaPlaybackStackTests.Run(check);
        HorizontalSwipeTests.Run(check);
        var modes = new MediaTrack { CanRepeat = true, CanShuffle = true, Repeat = MediaRepeat.List };
        check("Modes cycle list, single, shuffle, order, list", MusicPlaybackModes.Next(modes) == MusicPlaybackMode.Track
            && MusicPlaybackModes.Next(modes with { Repeat = MediaRepeat.Track }) == MusicPlaybackMode.Shuffle
            && MusicPlaybackModes.Next(modes with { Shuffle = true }) == MusicPlaybackMode.Order
            && MusicPlaybackModes.Next(modes with { Repeat = MediaRepeat.None }) == MusicPlaybackMode.List);
        check("Repeat-only sources omit shuffle", MusicPlaybackModes.Supported(modes with { CanShuffle = false }).SequenceEqual([MusicPlaybackMode.List, MusicPlaybackMode.Track, MusicPlaybackMode.Order]));
        check("Sources without modes omit the mode control", MusicPlaybackModes.Supported(new MediaTrack()).Count == 0);
        PageLayout(check);
        CompactLayout(check);
        var now = DateTimeOffset.UtcNow;
        const string credit = "{\"t\":1000,\"c\":[{\"tx\":\"作曲: \"},{\"tx\":\"测试作者\",\"li\":\"https://example.com/avatar\"}]}";
        check("New lyric JSON credits retain text and timing in LRC", Lyrics.Parse(credit + "\n[00:03]正文", null, 10, "test").At(1).Current == "作曲: 测试作者");
        var creditYrc = Lyrics.ParseYrc(credit + "\n{invalid}\n[3000,1000](3000,1000,0)正文", 10, "test");
        check("YRC credits have no invented word times and malformed metadata is ignored", creditYrc.Lines.Count == 2 && creditYrc.Lines[0].Text == "作曲: 测试作者" && creditYrc.Lines[0].Words is null && creditYrc.Lines[1].Words is { Count: 1 });
        var badCreditTime = Lyrics.ParseYrc("{\"t\":\"bad\",\"c\":[{\"tx\":\"甲\"}]}\n{\"t\":null,\"c\":[{\"tx\":\"乙\"}]}\n[3000,1000](3000,1000,0)正文", 10, "test");
        check("A non-numeric credit time is skipped without aborting the rest of the lyric", badCreditTime.Lines.Count == 1 && badCreditTime.Lines[0].Text == "正文");
        var simulated = Lyrics.Parse("[00:00]一二三四\n[00:04]下一行", null, 10, "test");
        var simulationTrack = new MediaTrack { End = TimeSpan.FromSeconds(10), ReportedPosition = TimeSpan.FromSeconds(2), PositionAt = now, State = MediaState.Playing };
        check("Simulated karaoke defaults off, in settings and in Karaoke itself", !new DeckSettings().MusicSimulatedKaraoke && simulated.Karaoke(simulationTrack, now).Words is null);
        var simulation = simulated.Karaoke(simulationTrack, now, simulate: true);
        check("Simulated karaoke sweeps half the line at its midpoint", simulation.Words is not null && Math.Abs(simulation.Sweep.Sung - 2) < 0.001);
        check("Simulated karaoke pauses with playback", simulated.Karaoke(simulationTrack with { State = MediaState.Paused }, now, simulate: true).Sweep.Rate == 0);
        var nativeTiming = Lyrics.ParseYrc("[0,4000](0,1000,0)一(1000,3000,0)二", 10, "test");
        check("Native word timing wins over simulation", nativeTiming.Karaoke(simulationTrack, now, simulate: true) == nativeTiming.Karaoke(simulationTrack, now));
        // Three lines sung at a character a second, then an interlude of 18 seconds before the last line.
        var interlude = Lyrics.Parse("[00:00]一二三四\n[00:04]五六七八\n[00:08]甲乙丙丁\n[00:30]下一句", null, 40, "test");
        MediaTrack PlayingAt(double seconds) => new() { End = TimeSpan.FromSeconds(40), ReportedPosition = TimeSpan.FromSeconds(seconds), PositionAt = now, State = MediaState.Playing };
        check("Simulated karaoke crosses a line at the song's pace, not over the interlude after it",
            Math.Abs(interlude.CharacterSeconds() - 1) < .001
            && interlude.Karaoke(PlayingAt(10), now, simulate: true).Sweep is { Rate: 1 } middle && Math.Abs(middle.Sung - 2) < .001);
        check("Simulated karaoke rests on the line's last character through the interlude",
            interlude.Karaoke(PlayingAt(13), now, simulate: true) is { Words: not null, Sweep: { Sung: 4, Rate: 0 } }
            && interlude.Karaoke(PlayingAt(29.9), now, simulate: true).Sweep is { Sung: 4, Rate: 0 }
            && interlude.Karaoke(PlayingAt(30.5), now, simulate: true).Sweep.Sung is > 0 and < 3);
        var lastLine = Lyrics.Parse("[00:00]一二\n[00:02]三四", null, 60, "test");
        check("The last line is swept at the song's pace, not until the song ends",
            lastLine.Karaoke(PlayingAt(3), now, simulate: true).Sweep is { Rate: 1 } && lastLine.Karaoke(PlayingAt(10), now, simulate: true).Sweep is { Sung: 2, Rate: 0 });
        var track = new MediaTrack { Title = "测试曲目", Artist = "测试歌手", Start = TimeSpan.FromSeconds(10), End = TimeSpan.FromSeconds(210), ReportedPosition = TimeSpan.FromSeconds(20), PositionAt = now, State = MediaState.Playing, Rate = 2 };
        check("Playback position applies rate and timeline origin", track.Position(now.AddSeconds(3)).TotalSeconds == 16);
        check("Paused position does not advance", (track with { State = MediaState.Paused }).Position(now.AddSeconds(30)).TotalSeconds == 10);
        check("Position never passes the media duration", track.Position(now.AddDays(1)) == track.Duration);
        check("Known duration without playback position is not a timeline", !(track with { PositionKnown = false }).HasTimeline && (track with { PositionKnown = false }).Position(now.AddMinutes(2)) == TimeSpan.Zero);
        check("Seeking respects advertised bounds and tick units", (track with { MinSeek = TimeSpan.FromSeconds(30), MaxSeek = TimeSpan.FromSeconds(150) }).SeekTicks(1) == TimeSpan.FromSeconds(150).Ticks);
        var lrc = Lyrics.Parse("[offset:-500]\n[00:02.00][00:06.25]同一行\n[00:20]后一行", null, 210, "test");
        check("LRC multiple timestamps and offsets are parsed", lrc.Synced && lrc.Lines.Count == 3 && lrc.Lines[0].Seconds == 1.5 && lrc.Lines[1].Seconds == 5.75);
        check("Lyrics show an instrumental introduction before the first timestamp", lrc.At(0).Current == "♪");
        check("Long lyric lines stay visible until the next timestamp", lrc.At(10.75).Current == "同一行" && lrc.At(12).Current == "同一行" && lrc.At(19.499).Current == "同一行" && lrc.At(19.5).Current == "后一行");
        var timed = Lyrics.Parse("[03:17.552]<03:17.552>我<03:17.855>也<03:18.143>可<03:18.479>以 <03:19.000>", null, 252, "test");
        check("Word timing tags are removed from LRC lines", timed.Lines.Count == 1 && timed.Lines[0].Text == "我也可以" && Math.Abs(timed.Lines[0].Seconds - 197.552) < 0.001);
        // <03:19.000> has no text after it; it is the boundary that ends 以, so the sweep crosses 以 until 199.0
        // instead of finishing the instant 以 starts at 198.479.
        check("A textless end tag bounds the last word's duration",
            timed.Lines[0].Words is { Count: 4 } four && Math.Abs(four[3].Duration - (199 - 198.479)) < 0.001
            && Math.Abs(timed.Karaoke(198.7).Sweep.Sung - 4) > 0.1 && timed.Karaoke(199).Sweep.Sung == 4);
        var prefixedLine = Lyrics.Parse("[00:01]前<00:02>后", null, 10, "test").Lines.Single();
        check("Text before the first word tag stays shown and rides on the first word without an invented time",
            prefixedLine.Text == "前后" && prefixedLine.Words is { Count: 1 } p && p[0].Count == 2 && Math.Abs(p[0].Time - 2) < 0.001);
        var offsetLyrics = Lyrics.Parse("[offset:-1000]\n[00:02]<00:02>甲<00:03>乙", null, 20, "test");
        var offsetLine = offsetLyrics.Lines.Single();
        check("LRC word times take the same offset as their line",
            offsetLine.Words is { Count: 2 } offsetWords && Math.Abs(offsetWords[0].Time - 1) < 0.001 && Math.Abs(offsetWords[1].Time - 2) < 0.001
            && offsetLyrics.Karaoke(1.2).Sweep.Sung is > 0 and < 1);
        check("Word timing tags are kept as the line's words (Karaoke)",
            timed.Lines[0].Words is { Count: 4 } words && words.Select(w => w.Count).SequenceEqual([1, 1, 1, 1])
            && Math.Abs(words[3].Time - 198.479) < 0.001 && words[3].Count == 1
            && Math.Abs(timed.Karaoke(197.6).Sweep.Sung - .16) < .01 && Math.Abs(timed.Karaoke(198.2).Sweep.Sung - 2.17) < .01
            && timed.Karaoke(200).Sweep.Sung == 4);
        check("A word is crossed a character at a time, and the sweep rests where the word ends (Karaoke)",
            timed.Karaoke(197.6).Sweep is { Rest: 1 } start && Math.Abs(start.Rate - 3.3) < .01
            && timed.Karaoke(198.2).Sweep.Rest == 3);
        var yrc = Lyrics.ParseYrc("[11470,2080](11470,300,0)被(11700,300,0)我(12000,200,0)弄(12200,260,0)丢\n[15300,6200](15300,634,0)爱(15934,366,0)情(17000,400,0)像(17370,370,0)游", 210, "网易云音乐");
        check("NetEase yrc words parse a line's tokens, absolute on the song's clock",
            yrc.Synced && yrc.Lines.Select(l => l.Text).SequenceEqual(["被我弄丢", "爱情像游"])
            && yrc.Lines[1].Words is { Count: 4 } yrcWords && Math.Abs(yrcWords[2].Time - 17.0) < 0.001
            && Math.Abs(yrcWords[1].Duration - 366 / 1000d) < 0.001
            && Math.Abs(yrc.Karaoke(11.999).Sweep.Sung - 1.997) < .01 && Math.Abs(yrc.Karaoke(12.4).Sweep.Sung - 3.77) < .01
            && yrc.Karaoke(16.5).Sweep == new LyricSweep(2, 0, 2));
        check("A word's own duration ends the sweep before the next one is due (Karaoke)",
            yrc.Karaoke(16.0).Sweep is { Rest: 2 } sungWord && Math.Abs(sungWord.Sung - 1.18) < .01 && Math.Abs(sungWord.Rate - 2.73) < .01);
        var yrcSeconds = Lyrics.ParseYrc("[10000,3000](10000,469,0)甲(10469,530,0)乙(10999,1,0)丙", 60, "test");
        check("NetEase yrc word times in milliseconds are read as seconds from the song's clock",
            yrcSeconds.Lines.Count == 1 && yrcSeconds.Lines[0].Words is { Count: 3 } secondsWords
            && Math.Abs(secondsWords[1].Time - 10.469) < 0.001 && Math.Abs(yrcSeconds.Karaoke(10.46).Sweep.Sung - .98) < .01
            && Math.Abs(yrcSeconds.Karaoke(10.5).Sweep.Sung - 1.06) < .01);
        var yrcLrc = Lyrics.ParseYrc("[00:11.470]被我弄丢", 60, "test");
        check("An LRC row mixed into the yrc field is kept as a line without words",
            yrcLrc.Lines is [{ Seconds: 11.470, Text: "被我弄丢" }] && yrcLrc.Lines[0].Words is null);
        var gap = Lyrics.Parse("[00:02]长句\n[00:14]\n[00:20]下一句", null, 40, "网易云音乐");
        check("Only timestamped blank lines start an instrumental gap", gap.At(13.999).Current == "长句" && gap.At(14).Current == "♪" && gap.At(19.999).Current == "♪" && gap.At(20).Current == "下一句");
        check("Seeking backwards from an explicit gap restores the lyric", gap.At(16).Current == "♪" && gap.At(8).Current == "长句");
        var pauses = Lyrics.Parse("[00:02]一句\n[00:05.59]\n[00:06.20]二句\n[00:10]\n[00:15]三句\n[00:18]\n[00:18.50]\n[00:19]四句\n[00:22]", null, 30, "QueMusic");
        check("Blank lines shorter than the gap keep the line before them shown",
            pauses.Lines.Select(l => l.Text).SequenceEqual(["一句", "二句", "", "三句", "四句", ""])
            && pauses.At(5.8).Current == "一句" && pauses.At(12).Current == "♪" && pauses.At(18.7).Current == "三句" && pauses.At(25).Current == "♪");
        check("Timestamped lyrics require a real playback position to synchronize", lrc.CanSynchronize(track) && !lrc.CanSynchronize(track with { PositionKnown = false }) && !lrc.CanSynchronize(track with { End = TimeSpan.Zero }));
        var plain = Lyrics.Parse(null, "甲\n乙", 100, "test");
        check("Plain lyrics retain text without fabricating timestamps", !plain.Synced && plain.Lines.Select(l => l.Text).SequenceEqual(["甲", "乙"]) && plain.Lines.All(l => l.Seconds == 0));
        check("Plain lyrics never select a timed line", !plain.CanSynchronize(track) && plain.At(0).Current == "" && plain.At(60).Current == "");
        var netease = Lyrics.Parse("[00:00.00] 作曲 : Yiruma\n[00:05.00]纯音乐，请欣赏\n", null, 200, "网易云音乐");
        var qq = Lyrics.Parse("[00:00:00]此歌曲为没有填词的纯音乐，请您欣赏", null, 200, "QQ 音乐");
        check("Credits with an instrumental notice mark the song instrumental, without lines", netease is { Instrumental: true, Lines.Count: 0 } && qq is { Instrumental: true, Lines.Count: 0 }
            && netease.At(30).Current == "♪" && Lyrics.Parse(null, "作曲：某人\n纯音乐，请欣赏", 200, "test").Instrumental);
        var sung = Lyrics.Parse("[00:00.00] 作曲 : 某人\n[00:05.00]纯音乐，请欣赏\n[00:12.00]第一句歌词", null, 200, "test");
        check("A notice among sung lines is a lyric, and a long interlude stays a gap", !sung.Instrumental && sung.Lines.Count == 3 && !gap.Instrumental && gap.At(16).Current == "♪");
        var song = Lyrics.Parse("[00:01]一\n[00:02]二\n[00:03]三\n[00:04]四\n[00:05]五", null, 10, "test");
        check("The lyric window gives the lines around the current one in the order they are sung, as many as there are",
            song.Around(3.5, 2, 2) is { Current: "三", Before: ["一", "二"], After: ["四", "五"] }
            && song.Around(1.5, 2, 3) is { Current: "一", Before: [], After: ["二", "三", "四"] }
            && song.Around(5.5, 1, 2) is { Current: "五", Before: ["四"], After: [] }
            && song.Around(0, 2, 1) is { Current: "♪", Before: [], After: ["一"] }
            && song.At(3.5) == ("二", "三", "四") && song.At(0) == ("", "♪", "一") && plain.Around(0, 2, 2) == LyricWindow.Empty);
        var hold = new LyricHold();
        check("A small step back of the position keeps the line just started (issue 263)",
            song.At(3.1, hold).Current == "三" && song.At(2.9, hold).Current == "三" && song.Around(2.2, 1, 1, hold).Current == "三" && song.At(3.2, hold).Current == "三");
        check("A step back of LyricHold.StepBack or more is a seek and shows the earlier line",
            song.At(1.4, hold).Current == "一" && song.At(4.2, hold).Current == "四" && song.At(1, hold).Current == "一");
        var fresh = Lyrics.Parse("[00:01]一\n[00:02]二\n[00:03]三\n[00:04]四\n[00:05]五", null, 10, "test");
        check("New lyrics start afresh, and the hold never moves a line forward", song.At(4.5, hold).Current == "四" && fresh.At(2.5, hold).Current == "二"
            && fresh.At(3.5, hold).Current == "三");
        using var handler = new LyricsHandler(); using var http = new HttpClient(handler); using var service = new LyricsService(http);
        check("Lyrics disabled sends no request", (await service.FindAsync(track, false, default)).Lines.Count == 0 && handler.Calls == 0);
        var result = await service.FindAsync(track, true, default);
        int calls = handler.Calls;
        check("Lyrics provider uses identified requests without credentials", result.Lines.Count == 1 && handler.Lrclib == 1 && handler.Identified && !handler.Authorization);
        await service.FindAsync(track, true, default);
        check("Repeated tracks are served from the lyrics cache", handler.Calls == calls);
        using var canceled = new CancellationTokenSource(); canceled.Cancel(); bool cancelled = false;
        try { await service.FindAsync(track with { Title = "另一首" }, true, canceled.Token); } catch (OperationCanceledException) { cancelled = true; }
        check("Cancelled lyrics queries do not issue requests", cancelled && handler.Calls == calls);
        var nativeLyrics = await service.FindAsync(track with { EmbeddedLyrics = "[00:02]播放器提供的完整歌词" }, true, default);
        check("Native full lyrics bypass online lookup", nativeLyrics.At(2).Current == "播放器提供的完整歌词" && handler.Calls == calls);
        using var versioned = new NeteaseLyricHandler(); using var versionedHttp = new HttpClient(versioned); using var versionedService = new LyricsService(versionedHttp);
        var firstVersion = await versionedService.FindAsync(track with { Source = "NetEase", SongId = "netease:2692035029" }, true, default);
        check("A NetEase lyric still at its first version is requested in full, word timing included, in one request",
            firstVersion.Lines.Select(l => l.Text).SequenceEqual(["逐字歌词"]) && firstVersion.Lines[0].Words is { Count: 3 }
            && firstVersion.At(0.8).Current == "逐字歌词" && Math.Abs(firstVersion.Karaoke(0.8).Sweep.Sung - 1.17) < .01
            && versioned.Requested.Count == 1 && versioned.Requested.All(u => !u.Contains("lv=1") && !u.Contains("yv=1") && u.Contains("yv=-1")));
        using var lineOnly = new NeteaseLyricHandler { WordTimed = false }; using var lineOnlyHttp = new HttpClient(lineOnly); using var lineOnlyService = new LyricsService(lineOnlyHttp);
        var lineOnlyLyrics = await lineOnlyService.FindAsync(track with { Source = "NetEase", SongId = "netease:2692035029" }, true, default);
        check("A NetEase song without word timing falls back to its plain lyric",
            lineOnlyLyrics.At(1.5).Current == "first" && lineOnlyLyrics.Lines[0].Words is null && lineOnly.Requested.Count == 1);
        async Task<(Lyrics Lyrics, List<Uri> Requested)> Served(Func<Uri, HttpResponseMessage> reply)
        {
            // LRCLIB is asked last; the providers before it answer with nothing.
            using var served = new ReplyHandler(uri => uri.Host == "lrclib.net" ? reply(uri) : new(HttpStatusCode.NotFound)); using var servedHttp = new HttpClient(served); using var servedService = new LyricsService(servedHttp);
            return (await servedService.FindAsync(track, true, default), served.Requested);
        }
        const string LrclibReply = "{\"trackName\":\"测试曲目\",\"artistName\":\"测试歌手\",\"duration\":200,\"syncedLyrics\":\"[00:01]歌词\"}";
        HttpResponseMessage Moved(string location) { var moved = new HttpResponseMessage(HttpStatusCode.Found); moved.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute); return moved; }
        var sameHost = await Served(uri => uri.AbsolutePath == "/moved" ? new(HttpStatusCode.OK) { Content = new StringContent(LrclibReply) } : Moved("/moved"));
        check("A lyrics redirect to HTTPS on the same host is followed", sameHost.Lyrics.Lines.Count == 1 && sameHost.Requested.Where(uri => uri.Host == "lrclib.net").ElementAt(1).ToString() == "https://lrclib.net/moved");
        var elsewhere = await Served(uri => uri.Host == "lrclib.net" ? Moved("https://lyrics.example/get") : new(HttpStatusCode.OK) { Content = new StringContent(LrclibReply) });
        check("A lyrics redirect to another host or to HTTP is not followed",
            elsewhere.Lyrics.Lines.Count == 0 && elsewhere.Requested.All(uri => uri.Host != "lyrics.example")
            && (await Served(uri => uri.Scheme == "https" ? Moved("http://lrclib.net/get") : new(HttpStatusCode.OK) { Content = new StringContent(LrclibReply) })).Requested.All(uri => uri.Scheme == "https"));
        var loop = await Served(uri => Moved("/again"));
        check("Lyrics redirects stop after a few hops", loop.Lyrics.Lines.Count == 0 && loop.Requested.Count(uri => uri.Host == "lrclib.net") <= 3 * 2);
        string padded = LrclibReply.Insert(1, "\"pad\":\"" + new string('x', LyricsService.MaxResponseBytes) + "\",");
        var large = await Served(_ => new(HttpStatusCode.OK) { Content = new StringContent(padded) });
        check("A lyrics reply over the size limit is given up", large.Lyrics.Lines.Count == 0);
        var undeclared = await Served(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(padded))) });
        check("A lyrics reply without a declared length is cut off at the limit", undeclared.Lyrics.Lines.Count == 0);
        var bom = await Served(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(LrclibReply)]) });
        check("A lyrics reply under the limit is still read, byte order mark included", bom.Lyrics.Lines.Count == 1);
        await QqLyricsTests.Run(check);
        await LyricMatchTests.Run(check);
    }
    private sealed class ReplyHandler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public readonly List<Uri> Requested = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requested) Requested.Add(request.RequestUri!);
            return Task.FromResult(reply(request.RequestUri!));
        }
    }
    private static void PageLayout(Action<string, bool> check)
    {
        const double width = 560;
        var waiting = MusicLayout.Calculate(width, 280, false, true, lyricsExpected: true);
        var playing = MusicLayout.Calculate(width, 280, true, true, lyricsExpected: true);
        check("Loading lyrics leaves the titles and cover in place",
            waiting.HeaderHeight == playing.HeaderHeight && waiting.CoverY == playing.CoverY
            && waiting.LyricLines == 0 && playing.LyricLines > 0);
        var columns = playing.Columns(true);
        check("Without artwork both the title and the lyrics have room",
            columns is { Cover: 0, SideCover: 0, InfoWidth: > 0, LyricLines: > 0 });
        var withoutTimeline = MusicLayout.Calculate(width, 280, true, false);
        check("A source without a timeline leaves its row free", withoutTimeline.ProgressHeight == 0);

        // Shrinking the panel used to make a third lyric line reappear between two shorter layouts.
        var previous = MusicLayout.Calculate(width, DeckPages.MaxHeight, true, true);
        double? heightWithExtraLine = null;
        for (double height = DeckPages.MaxHeight - 1; height >= DeckPages.MinHeight; height--)
        {
            var next = MusicLayout.Calculate(width, height, true, true);
            if (next.LyricLines > previous.LyricLines || next.Columns(true).LyricLines > previous.Columns(true).LyricLines
                || next.LyricOthers > previous.LyricOthers)
            {
                heightWithExtraLine = height;
                break;
            }
            previous = next;
        }
        check("Shrinking the music page never brings a lyric line back"
            + (heightWithExtraLine is { } h ? $" (height {h})" : ""), heightWithExtraLine is null);
    }

    // NetEase's lyric endpoint answers lv=<held version> (and yv for the word-timed yrc) with an empty lyric unless its own
    // version is newer.
    private sealed class NeteaseLyricHandler : HttpMessageHandler
    {
        public readonly List<string> Requested = [];
        public bool WordTimed { get; init; } = true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString(); Requested.Add(url);
            if (!url.StartsWith("https://music.163.com/api/song/lyric?", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            static bool Held(string url, string name) => System.Text.RegularExpressions.Regex.Match(url, $@"[?&]{name}=(-?\d+)") is { Success: true } held && int.Parse(held.Groups[1].Value) >= 1;
            string lyric = Held(url, "lv") ? "" : "[00:01]first";
            string yrc = !WordTimed || Held(url, "yv") ? "" : "[0,0](0,0,0)逐(700,600,0)字(1300,600,0)歌词";
            var body = $"{{\"lrc\":{{\"version\":1,\"lyric\":\"{lyric}\"}},\"yrc\":{{\"version\":1,\"lyric\":\"{yrc}\"}},\"code\":200}}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
    private sealed class LyricsHandler : HttpMessageHandler
    {
        // LRCLIB answers; the providers asked before it have nothing.
        public int Calls, Lrclib; public bool Identified = true, Authorization;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++; Identified &= request.Headers.UserAgent.ToString().Contains("BrimDeck"); Authorization |= request.Headers.Authorization is not null;
            if (request.RequestUri!.Host != "lrclib.net") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            Lrclib++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"trackName\":\"测试曲目\",\"artistName\":\"测试歌手\",\"duration\":200,\"syncedLyrics\":\"[00:01]歌词\"}") });
        }
    }
    // The collapsed row for any width and height: regions that clip instead of hiding, sizes that follow the height.
    private static void CompactLayout(Action<string, bool> check)
    {
        var narrow = CompactMusicLayout.Calculate(178, 1, true, 4, true, 33);
        var wide = CompactMusicLayout.Calculate(400, 1, true, 4, true, 33);
        check("A narrow music row rotates its rings and a wide row shows them together",
            narrow.ScrollRings && wide.VisibleRings == 4 && !wide.ScrollRings && wide.TextWidth > narrow.TextWidth);
        var empty = CompactMusicLayout.Calculate(double.NaN, 1, true, 4, true, 33);
        check("An invalid available width leaves no space for lyrics or rings", empty.TextWidth == 0 && empty.RingWidth == 0);
        // The 23:20 / 23:21 report: six rings beside a lyric, a few DIPs short of fitting them all, used to rotate three rings
        // in 40 % of the middle, and one DIP wider showed all six beside the lyric's 56 DIP: 60 DIP moved at once.
        double sideRegions = 28 + 26;
        var before = CompactMusicLayout.Calculate(sideRegions + 175, 1, true, 6, true, 0);
        var after = CompactMusicLayout.Calculate(sideRegions + 176, 1, true, 6, true, 0);
        check("One DIP across the old all-rings threshold moves the rings and the lyric by at most one DIP",
            Math.Abs(after.RingWidth - before.RingWidth) <= 1 && Math.Abs(after.TextWidth - before.TextWidth) <= 1 && before.ScrollRings && after.ScrollRings);
        // Music backdrop rules: suppressed in preview, high contrast, non-music open pages, and the slim Line indicator,
        // and scaled down by surface transparency so a translucent panel stays transparent on music too.
        check("Music backdrop suppresses preview, high contrast, non-music pages, and collapsed Line style",
            MusicBackdropRules.ActiveMode(preview: true, highContrast: false, expanded: true, isMusicPage: true, CompactStyle.Notch, MusicBackdrop.Cover, MusicBackdrop.Glow) == MusicBackdrop.None
            && MusicBackdropRules.ActiveMode(preview: false, highContrast: true, expanded: true, isMusicPage: true, CompactStyle.Notch, MusicBackdrop.Cover, MusicBackdrop.Glow) == MusicBackdrop.None
            && MusicBackdropRules.ActiveMode(preview: false, highContrast: false, expanded: true, isMusicPage: false, CompactStyle.Notch, MusicBackdrop.Cover, MusicBackdrop.Glow) == MusicBackdrop.None
            && MusicBackdropRules.ActiveMode(preview: false, highContrast: false, expanded: true, isMusicPage: true, CompactStyle.Line, MusicBackdrop.Cover, MusicBackdrop.Glow) == MusicBackdrop.Cover
            && MusicBackdropRules.ActiveMode(preview: false, highContrast: false, expanded: false, isMusicPage: true, CompactStyle.Line, MusicBackdrop.Cover, MusicBackdrop.Glow) == MusicBackdrop.None
            && MusicBackdropRules.ActiveMode(preview: false, highContrast: false, expanded: false, isMusicPage: false, CompactStyle.Notch, MusicBackdrop.Cover, MusicBackdrop.Glow) == MusicBackdrop.Glow
            && MusicBackdropRules.ActiveMode(preview: false, highContrast: false, expanded: false, isMusicPage: false, CompactStyle.Capsule, MusicBackdrop.None, MusicBackdrop.Cover) == MusicBackdrop.Cover);
        check("Music backdrop opacity tracks surface transparency and clamps to [0, 1]",
            MusicBackdropRules.TargetOpacity(MusicBackdrop.None, 0) == 0
            && Math.Abs(MusicBackdropRules.TargetOpacity(MusicBackdrop.Cover, 0) - 1) < 1e-9
            && Math.Abs(MusicBackdropRules.TargetOpacity(MusicBackdrop.Glow, 40) - 0.6) < 1e-9
            && MusicBackdropRules.TargetOpacity(MusicBackdrop.Cover, 100) == 0
            && MusicBackdropRules.TargetOpacity(MusicBackdrop.Glow, 150) == 0
            && Math.Abs(MusicBackdropRules.TargetOpacity(MusicBackdrop.Glow, -20) - 1) < 1e-9);
    }
}
