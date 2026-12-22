using System;
using System.IO;
using System.Linq;
using ZaxLet;

// Self-check PrayerCalc: Bandung 2 Nov 2026 (WIB) schedule from ReyLand photo: 04.04, 11.37, 14.52, 17.47, 18.59.
// 5-minute tolerance for Bandung city coordinates; other candidates are only printed for comparison.
var expect = new[] { "04:04", "11:37", "14:52", "17:47", "18:59" };
var candidates = new (string Name, double Lat, double Lon)[]
{
    ("Bandung kota", -6.9175, 107.6191), ("Coblong", -6.8915, 107.6107), ("Jakarta", -6.2088, 106.8456),
};

int fail = 0;
foreach (var c in candidates)
{
    var t = PrayerCalc.Compute(new DateTime(2026, 11, 2), c.Lat, c.Lon, 7);
    Console.Write($"{c.Name,-14}");
    var all = t.All;
    for (int i = 0; i < 5; i++)
    {
        var got = all[i].At;
        var diff = (got.TimeOfDay - TimeSpan.Parse(expect[i])).TotalMinutes;
        Console.Write($" {all[i].Name} {got:HH:mm} ({diff:+0;-0;0})");
        if (c.Name == "Bandung kota" && Math.Abs(diff) > 5) fail++;
    }
    Console.WriteLine();
}

// Self-check LRC lyrics parser (LRCLIB format) and Claude quota response
var lrc = "[00:12.50] Baris satu\n[00:20.00][01:05.25] Ulang\n[00:30.00] \nbukan baris";
var lines = Lrc.Parse(lrc);
bool lrcOk = lines.Count == 4 && lines[0].At == TimeSpan.FromSeconds(12.5) && lines[1].Text == "Ulang" && lines[3].At == TimeSpan.FromSeconds(65.25);
Console.WriteLine(lrcOk ? "LRC OK" : "LRC GAGAL");
if (!lrcOk) fail++;


// Self-check free-form duration text
bool D(string t, double bare, double want) => DurText.Parse(t, bare, out var s) && Math.Abs(s - want) < 1e-6;
bool durOk = D("10m", 1, 600) && D("1.5 jam", 1, 5400) && D("1j30m", 1, 5400) && D("30", 1, 30) && D("25", 60, 1500) && D("500ms", 1, 0.5)
             && D("1,5 mnt", 1, 90) && !DurText.Parse("abc", 1, out _) && DurText.Fmt(5400) == "1 jam 30 mnt" && DurText.Fmt(90) == "1 mnt 30 dtk"
             // rounding must carry into the next unit, never "60 dtk" or "60 mnt"
             && DurText.Fmt(0.9999) == "1 dtk" && DurText.Fmt(59.9) == "59.9 dtk" && DurText.Fmt(59.96) == "1 mnt" && DurText.Fmt(119.6) == "2 mnt"
             && DurText.Fmt(3599.6) == "1 jam" && DurText.Fmt(7199) == "2 jam";
Console.WriteLine(durOk ? "DUR OK" : "DUR GAGAL");
if (!durOk) fail++;


// Self-check romaji (local kana; kanji lines without reader = null)
bool R(string t, string want) => Romaji.Of(t) == want;
bool romOk = R("くるくるまわる", "kurukurumawaru") && R("クローバー・クラブ", "kuroobaa kurabu") && R("きっと", "kitto") && R("こんにちは", "konnichiha") && R("しんあい", "shin'ai") && R("ちょっと", "chotto") && R("まっちゃ", "matcha") && R("わたし は", "watashi wa") && Romaji.Of("世界が") == null && Romaji.Of("la la la") == null;
Console.WriteLine(romOk ? "ROMAJI OK" : "ROMAJI GAGAL");
if (!romOk) fail++;


// Self-check YouTube title recognition and Latin transliteration (pinyin, Hangul, Cyrillic, Greek, Arabic); Han language is decided per song
var tid = TrackId.Parse("Tame Impala - New Person, Same Old Mistakes (Audio)", "tameimpalaVEVO");
var tid2 = TrackId.Parse("Bohemian Rhapsody - Remastered 2011", "Queen");
var tid3 = TrackId.Parse("YOASOBI「夜に駆ける」 Official Music Video", "YOASOBI");
var tid4 = TrackId.Parse("Linkin Park - Numb [Official Music Video] [4K Upgrade]", "Linkin Park");
var tid5 = TrackId.Parse("Joji - Slow Dancing in the Dark", "Lofi Girl");
var tid6 = TrackId.Parse("Numb", "Linkin Park - Topic");
bool idOk = tid.Show == new TrackId.Track("New Person, Same Old Mistakes", "Tame Impala")
            && tid2.Show.Title == "Bohemian Rhapsody - Remastered 2011" && tid2.Search[0] == new TrackId.Track("Bohemian Rhapsody", "Queen")
            && tid3.Show == new TrackId.Track("夜に駆ける", "YOASOBI")
            && tid4.Show == new TrackId.Track("Numb", "Linkin Park")
            && tid5.Search[0] == new TrackId.Track("Slow Dancing in the Dark", "Joji") && tid5.Search[1].Title == "Joji"
            && tid6.Show == new TrackId.Track("Numb", "Linkin Park");
Console.WriteLine(idOk ? "TRACKID OK" : "TRACKID GAGAL " + tid.Show + " | " + tid2.Show + " | " + tid3.Show + " | " + tid4.Show + " | " + tid5.Search[0] + " | " + tid6.Show);
if (!idOk) fail++;

// pinyin table now comes from the Latin Script Pack: create from a real-format snippet (pinyin-data) for testing
var pyTxt = "# version: 0.16.0\n# source: x\nU+3007: líng,yuán,xīng  # 〇\nU+4E2D: zhōng,zhòng  # 中\nU+56FD: guó  # 国\nU+6211: wǒ  # 我\nU+7231: ài  # 爱\nU+4F60: nǐ,nì  # 你\nU+7684: de,dī,dí  # 的\nU+4E16: shì  # 世\nU+754C: jiè  # 界\nU+9F9C: guī,jūn,qiū  # 龜\nU+1F600: x  # di luar BMP\nU+0041: a  # bukan CJK\nU+4E2E: \n";
var pyGz = PinyinPack.Convert(pyTxt);
var pyFile = Path.Combine(Path.GetTempPath(), "zx-pinyin-test.gz"); File.WriteAllBytes(pyFile, pyGz);
bool noPackOk = Translit.PinyinFile == null && !Translit.PinyinReady;
Translit.PinyinFile = pyFile; Translit.ResetPinyin();
using (var chk = new System.IO.Compression.GZipStream(new MemoryStream(pyGz), System.IO.Compression.CompressionMode.Decompress)) using (var pyRd = new StreamReader(chk))
{ var body = pyRd.ReadToEnd(); noPackOk &= body.Contains("中zhōng\n") && !body.Contains("zhòng") && !body.Contains("x\n") && body.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 10; }
Console.WriteLine(noPackOk ? "PINYIN PACK OK" : "PINYIN PACK GAGAL");
if (!noPackOk) fail++;
Translit.Begin(new[] { "我爱你中国" });
Translit.PinyinFile = Path.Combine(Path.GetTempPath(), "tidak-ada.gz"); Translit.ResetPinyin();
bool absent = Translit.Of("我爱你中国") == null;   // without pack: unchanged, not garbled
Translit.PinyinFile = pyFile; Translit.ResetPinyin();
Console.WriteLine(absent ? "PINYIN TANPA PAKET OK" : "PINYIN TANPA PAKET GAGAL");
if (!absent) fail++;
var tl = new[] { "我爱你中国", "愿你平安 快乐", "音乐 的 世界", "다시 만나요 한국어", "Я люблю тебя, мой друг", "Привіт, як справи", "Καλημέρα κόσμε", "حبيبي تعال", "الكتاب", "la la la" };
Translit.Begin(new[] { "我爱你", "愿你平安" });
bool zhOk = Translit.Lang == "zh" && Translit.Of("我爱你中国") == "wǒ ài nǐ zhōng guó" && Translit.Of("音乐 的 世界") == "yīn yuè de shì jiè";
Translit.Begin(new[] { "世界が", "愛してる", "夜" });
bool jaOk = Translit.Lang == "ja" && Translit.Of("愛してる") == null;   // kanji needs addon; kana-only is handled by Romaji
Translit.Begin(Enumerable.Repeat("我爱你中国愿你平安快乐", 20).Append("の"));   // a single stray kana doesn't flip a Mandarin song
bool strayOk = Translit.Lang == "zh";
Translit.Begin(new[] { "夜" }, "夜に駆ける", "YOASOBI");                // Han-only lyrics, kana in title = Japanese
bool hintOk = Translit.Lang == "ja";
Translit.Begin(new string[0]);
bool otherOk = Translit.Of("다시 만나요") == "dasi mannayo" && Translit.Of("한국어") == "hangugeo" && Translit.Of("Я люблю тебя, мой друг") == "Ya lyublyu tebya, moy drug"
               && Translit.Of("Привіт, як справи") == "Pryvit, yak spravy" && Translit.Of("Καλημέρα κόσμε") == "Kalimera kosme" && Translit.Of("حبيبي") == "habibi" && Translit.Of("la la la") == null;
foreach (var l in tl) Console.WriteLine("  " + l + " => " + Translit.Of(l));
bool trOk = zhOk && jaOk && strayOk && hintOk && otherOk;
Console.WriteLine(trOk ? "TRANSLIT OK" : $"TRANSLIT GAGAL zh={zhOk} ja={jaOk} stray={strayOk} hint={hintOk} other={otherOk}");
if (!trOk) fail++;


// Self-check FFT: 1 kHz sine dominates vocal band, 100 Hz sine does not
var fw = Dsp.Hann(1024);
(double, double) Sine(double hz) { var f = new float[1024]; for (int i = 0; i < 1024; i++) f[i] = (float)Math.Sin(2 * Math.PI * hz * i / 48000); var r = Dsp.BandPower(f, fw, 48000, 300, 3400, 60, 12000); return (r.Band, r.All); }
var (b1, a1) = Sine(1000); var (b2, a2) = Sine(100);
bool dspOk = b1 / a1 > 0.9 && b2 / a2 < 0.1;
Console.WriteLine(dspOk ? "DSP OK" : "DSP GAGAL");
if (!dspOk) fail++;


// Self-check vocal model: two separated clusters must be learned
var vm = new VocalModel(); var rr = new Random(3);
for (int i = 0; i < 300; i++) { vm.Add(new float[] { (float)(rr.NextDouble() + 2), (float)(rr.NextDouble() - 3), (float)rr.NextDouble(), 1f + (float)rr.NextDouble(), 1f }, true); vm.Add(new float[] { (float)(rr.NextDouble() - 1), (float)(rr.NextDouble() - 5), (float)rr.NextDouble(), (float)rr.NextDouble() * 0.5f, 1f }, false); }
vm.Train();
bool vmOk = vm.Ready && vm.Accuracy > 0.95;
Console.WriteLine(vmOk ? "VOCAL MODEL OK" : "VOCAL MODEL GAGAL " + vm.Accuracy);
if (!vmOk) fail++;

// Self-check YouTube tracklist (compilation description) and video selection from search results
var chs = YtChapters.ParseChapters("Compilation!\n\n00:00:00 Tsukino Mito · 浮遊感UFO\n00:04:55 Tokyo Shoegazer · Constellations\n[11:13] 3. CONDOR44 - 00203\n1:20:59 Erio wo Kamattechan · Os\nlink: https://x.y/1:2");
var searchHtml = "<script>var ytInitialData = {\"a\":[{\"videoRenderer\":{\"videoId\":\"bad1\",\"title\":{\"runs\":[{\"text\":\"Other\"}]},\"lengthText\":{\"simpleText\":\"4:37\"}}},{\"videoRenderer\":{\"videoId\":\"good\",\"title\":{\"runs\":[{\"text\":\"THE SHOES ARE GAZING\"}]},\"lengthText\":{\"simpleText\":\"2:55:18\"}}}]};</script>";
bool chOk = chs != null && chs.Count == 4 && chs[1].At == new TimeSpan(0, 4, 55) && chs[2].Text == "CONDOR44 - 00203" && chs[3].At == new TimeSpan(1, 20, 59)
            && YtChapters.ParseChapters("00:00 a\n00:30 b") == null && YtChapters.ParseChapters("1:00 a\n2:00 b\n3:00 c") == null
            && YtChapters.PickVideo(searchHtml, "THE SHOES ARE GAZING", 10516) == "good" && YtChapters.PickVideo(searchHtml, "THE SHOES ARE GAZING", 600) == null
            && TrackId.Parse("Coaltar of the Deepers · DEAR FUTURE", "").Show == new TrackId.Track("DEAR FUTURE", "Coaltar of the Deepers");
Console.WriteLine(chOk ? "CHAPTERS OK" : "CHAPTERS GAGAL");
if (!chOk) fail++;

// Self-check song recognizer: 16 kHz WAV from 48 kHz, timecode, and AudD responses (recognized, unrecognized, rejected)
var wav = SongId.ToWav16k(new float[48000], 48000);
bool idsOk = wav.Length == 44 + 16000 * 2 && System.Text.Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && BitConverter.ToInt32(wav, 24) == 16000
             && SongId.ParseTimecode("01:23") == 83 && SongId.ParseTimecode("1:02:03") == 3723 && SongId.ParseTimecode("x") == -1
             && SongId.ParseResponse("{\"status\":\"success\",\"result\":{\"artist\":\"Cymbals\",\"title\":\"Higher than the Sun\",\"timecode\":\"00:35\"}}") is { Title: "Higher than the Sun", At: 35 }
             && SongId.ParseResponse("{\"status\":\"success\",\"result\":null}") == null;
try { SongId.ParseResponse("{\"status\":\"error\",\"error\":{\"error_code\":901,\"error_message\":\"bad token\"}}"); idsOk = false; } catch (InvalidOperationException e) { idsOk &= e.Message == "bad token"; }
Console.WriteLine(idsOk ? "SONGID OK" : "SONGID GAGAL");
if (!idsOk) fail++;

// Live test against youtube.com (optional): dotnet run -- --live "video title" "channel" seconds
if (args.Length == 4 && args[0] == "--live")
{
    var live = YtChapters.FetchAsync(args[1], args[2], double.Parse(args[3])).GetAwaiter().GetResult();
    Console.WriteLine(live == null ? "LIVE: tidak ada daftar lagu" : $"LIVE: {live.Count} segmen, pertama '{live[0].Text}', ke-4 '{live[3].At} {live[3].Text}'");
}

// Self-check quota from Claude Desktop app: newest snapshot with numbers wins, empty snapshots skipped
var du = DesktopUsage.ParseLatest("{\"version\":2,\"samples\":[{\"t\":100,\"org\":\"a\",\"u\":{\"fh\":10,\"sd\":2}},{\"t\":300,\"org\":\"a\",\"u\":{\"fh\":32,\"sd\":66}},{\"t\":400,\"org\":\"a\",\"u\":{}}]}");
bool duOk = du is { T: 300, FiveHour: 32, Weekly: 66 } && DesktopUsage.ParseLatest("{\"samples\":[]}") == null && DesktopUsage.ParseLatest("{\"x\":1}") == null
            && DesktopUsage.ParseLatest("{\"samples\":[{\"t\":5,\"u\":{\"sd\":7}}]}") is { FiveHour: -1, Weekly: 7 };
Console.WriteLine(duOk ? "DESKTOP USAGE OK" : "DESKTOP USAGE GAGAL");
if (!duOk) fail++;

// Self-check auto-update: version, GitHub release (digest and .sha256 file), hash, host, and safe extraction (zip-slip)
var rel = UpdateCheck.ParseRelease("{\"tag_name\":\"v1.1.0\",\"body\":\"catatan\",\"assets\":[{\"name\":\"ZaxLetSetup.exe\",\"browser_download_url\":\"https://github.com/a/b/x.exe\"},{\"name\":\"ZaxLet-update.zip\",\"browser_download_url\":\"https://github.com/a/b/u.zip\",\"digest\":\"sha256:" + new string('A', 64) + "\"}]}");
var rel2 = UpdateCheck.ParseRelease("{\"tag_name\":\"1.2\",\"assets\":[{\"name\":\"ZaxLet-update.zip\",\"browser_download_url\":\"https://github.com/a/b/u.zip\"},{\"name\":\"ZaxLet-update.zip.sha256\",\"browser_download_url\":\"https://github.com/a/b/u.sha\"}]}");
var tmpU = Path.Combine(Path.GetTempPath(), "zx-upd-test"); if (Directory.Exists(tmpU)) Directory.Delete(tmpU, true); Directory.CreateDirectory(tmpU);
var okZip = Path.Combine(tmpU, "ok.zip"); var badZip = Path.Combine(tmpU, "bad.zip");
void MakeZip(string path, params string[] names)
{
    using var z = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
    foreach (var n in names) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write("x"); }   // one entry closed before the next is created
}
MakeZip(okZip, "ZaxLet.exe", "sub/a.txt");
MakeZip(badZip, "ZaxLet.exe", "../evil.txt");
var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(okZip))).ToLowerInvariant();
bool slip = false; try { UpdateCheck.ExtractSafe(badZip, Path.Combine(tmpU, "out-bad")); } catch (InvalidDataException) { slip = true; }
UpdateCheck.ExtractSafe(okZip, Path.Combine(tmpU, "out-ok"));
bool updOk = rel is { Tag: "v1.1.0", Sha256: var h1, Url: "https://github.com/a/b/u.zip" } && h1 == new string('a', 64) && UpdateCheck.IsNewer(rel.Version, new Version(1, 0, 0)) && !UpdateCheck.IsNewer(new Version(1, 0, 0), new Version(1, 0, 0))
             && rel2 is { Sha256: "", ShaUrl: "https://github.com/a/b/u.sha" } && UpdateCheck.IsNewer(rel2.Version, new Version(1, 1, 0)) && UpdateCheck.ParseRelease("{\"tag_name\":\"v2\",\"assets\":[]}") == null
             && UpdateCheck.ReadShaFile(sha + "  ZaxLet-update.zip\n") == sha && UpdateCheck.ReadShaFile("zzz") == "" && UpdateCheck.Verify(okZip, sha) && !UpdateCheck.Verify(okZip, new string('0', 64)) && !UpdateCheck.Verify(okZip, "")
             && UpdateCheck.HostAllowed("https://github.com/x") && UpdateCheck.HostAllowed("https://api.github.com/x") && UpdateCheck.HostAllowed("https://objects.githubusercontent.com/x")
             && !UpdateCheck.HostAllowed("https://evilgithub.com/x") && !UpdateCheck.HostAllowed("https://github.com.evil.io/x") && !UpdateCheck.HostAllowed("https://evil-githubusercontent.com/x") && !UpdateCheck.HostAllowed("http://github.com/x")
             && slip && File.Exists(Path.Combine(tmpU, "out-ok", "sub", "a.txt")) && !File.Exists(Path.Combine(tmpU, "evil.txt"));
Directory.Delete(tmpU, true);
Console.WriteLine(updOk ? "UPDATE OK" : "UPDATE GAGAL");
if (!updOk) fail++;

// Self-check settings backup: secrets excluded on export, preserved on restore, foreign files rejected
var cur = "{\"Accent\":\"pink\",\"ShareToken\":\"RAHASIA\",\"SongIdToken\":\"T\",\"DiscordSecret\":\"\",\"HoverOpen\":true}";
var exp = SettingsBackup.Export(cur);
var imp = SettingsBackup.Import(exp.Replace("\"pink\"", "\"blue\"").Replace("true", "false"), cur);
bool badRej = false; try { SettingsBackup.Import("{\"a\":1}", cur); } catch (FormatException) { badRej = true; }
bool bkOk = !exp.Contains("RAHASIA") && exp.Contains("\"zaxlet\": 1") && imp.Contains("\"blue\"") && imp.Contains("\"RAHASIA\"") && imp.Contains("\"HoverOpen\":false") && badRej;
Console.WriteLine(bkOk ? "BACKUP OK" : "BACKUP GAGAL " + imp);
if (!bkOk) fail++;

// Self-check completed downloads: temporary browser files ignored, renamed final files reported once size stabilizes
var dlDir = Path.Combine(Path.GetTempPath(), "zx-dl-test"); if (Directory.Exists(dlDir)) Directory.Delete(dlDir, true); Directory.CreateDirectory(dlDir);
var dlGot = new System.Collections.Concurrent.ConcurrentBag<string>();
var dw = new DownloadWatch(); dw.Finished += p => dlGot.Add(Path.GetFileName(p)); dw.Start(dlDir);
File.WriteAllText(Path.Combine(dlDir, "lagu.crdownload"), "setengah");
File.WriteAllText(Path.Combine(dlDir, "catatan.txt"), "langsung jadi");
System.Threading.Thread.Sleep(300);
File.Move(Path.Combine(dlDir, "lagu.crdownload"), Path.Combine(dlDir, "lagu.mp3"));
System.Threading.Thread.Sleep(2600);
bool dlOk = dlGot.Contains("lagu.mp3") && dlGot.Contains("catatan.txt") && !dlGot.Any(n => n.EndsWith(".crdownload")) && DownloadWatch.IsTemp("x.PART") && !DownloadWatch.IsTemp("x.zip");
Console.WriteLine(dlOk ? "DOWNLOAD OK" : "DOWNLOAD GAGAL: " + string.Join(",", dlGot));
if (!dlOk) fail++;
Directory.Delete(dlDir, true);

// Self-check language: English translates existing keys, unknown keys stay Indonesian, duration format and units change accordingly
L.Init("en");
bool langOk = L.T("Kirim") == "Send" && L.T("teks yang tidak ada") == "teks yang tidak ada" && L.F("Shelf · {0} file", 3) == "Shelf · 3 files" && DurText.Fmt(5400) == "1 h 30 min"
    && L.T("Seret gambar atau PDF ke sini") == "Drop an image or PDF here"
    && L.T("Tidak dipakai selama visualizer audio menyala") == "Not used while the audio visualizer is on" && L.F("+{0} lagi", 2) == "+2 more";
L.Init("id");
langOk = langOk && L.T("Kirim") == "Kirim" && DurText.Fmt(5400) == "1 jam 30 mnt";
Console.WriteLine(langOk ? "LANG OK" : "LANG GAGAL");
if (!langOk) fail++;

// Self-check OTP code detector in notifications: requires keyword + 4-8 digit number; prices, year-without-keyword, and plain text are not treated as codes
bool otpOk = Otp.Find("Bank Rey", "Kode OTP kamu 482913. Jangan bagikan.") == "482913"
             && Otp.Find("Google", "G-123 456 is your verification code") == "123456"
             && Otp.Find("Shopee", "Gunakan 5821 sebagai kode verifikasi") == "5821"
             && Otp.Find("Toko", "Total pembayaran Rp 150.000 sudah diterima") == null
             && Otp.Find("Kakak", "Nanti jam 19.30 ya, bawa 12345") == null
             && Otp.Find(null, null) == null;
Console.WriteLine(otpOk ? "OTP OK" : "OTP GAGAL");
if (!otpOk) fail++;

// Self-check weekly worship schedule and open-meteo weather reader
var wl = Worship.Parse("min 08:00 Kebaktian; jum,sab 18.30 Latihan koor; tiap 21:00 Doa\nrusak; sen 25:00 salah");
var due = new System.Collections.Generic.List<Worship.Item>(Worship.Due(wl, new DateTime(2026, 11, 8, 8, 1, 0)));   // Sunday 08:01
var wj2 = "{\"current\":{\"temperature_2m\":27.4,\"weather_code\":61},\"hourly\":{\"time\":[\"2026-11-06T09:00\",\"2026-11-06T10:00\",\"2026-11-06T11:00\",\"2026-11-06T15:00\"],\"precipitation_probability\":[10,70,20,95]}}";
var wr = WeatherParse.Read(wj2, new DateTime(2026, 11, 6, 9, 30, 0));
bool worshipOk = wl.Count == 1 + 2 + 7                  // Sun | Fri+Sat | daily (7 days); malformed lines and 25:00 skipped
            && due.Count == 1 && due[0].Label == "Kebaktian"
            && Worship.Parse("jum 12.00").Count == 1 && Worship.Parse("jum 12.00")[0].Label == ""
            && wr != null && wr.Temp == 27.4 && wr.Code == 61 && wr.RainNext2h == 70   // 15:00 is outside the 2-hour window
            && WeatherParse.Read("bukan json", DateTime.Now) == null && WeatherParse.Describe(95) == "Badai petir";
Console.WriteLine(worshipOk ? "WORSHIP/WEATHER OK" : $"WORSHIP/WEATHER GAGAL {wl.Count} {due.Count} {wr}");
if (!worshipOk) fail++;

// Self-check music source filter and Windows accent color
bool miscOk = MediaFilter.Ignored("Discord.exe", "discord, zoom") && MediaFilter.Ignored("us.zoom.Zoom", "Zoom") && !MediaFilter.Ignored("Spotify.exe", "discord, zoom")
              && !MediaFilter.Ignored("Spotify.exe", "") && !MediaFilter.Ignored("Spotify.exe", "s") && !MediaFilter.Ignored(null, "discord")
              && AccentColor.FromAbgr(unchecked((int)0xFFD77800)) != "0078D7"          // dark Windows blue (R0 G120 B215): brightened
              && AccentColor.FromAbgr(unchecked((int)0xFFFFFF00)) == "00FFFF"          // already bright (cyan): unchanged
              && AccentColor.FromAbgr(unchecked((int)0xFF000000)).Length == 6;
var qc = new[] { QuickCmd.Parse("t 10m"), QuickCmd.Parse("timer 90"), QuickCmd.Parse("catat beli susu"), QuickCmd.Parse("minum"), QuickCmd.Parse("minum 250"), QuickCmd.Parse("tema Neon"), QuickCmd.Parse("sembunyi") };
miscOk = miscOk && qc[0] is { Kind: QuickCmd.Kind.Timer, Value: 600 } && qc[1] is { Kind: QuickCmd.Kind.Timer, Value: 5400 }
          && qc[2] is { Kind: QuickCmd.Kind.Note, Arg: "beli susu" } && qc[3] is { Kind: QuickCmd.Kind.Water, Value: 0 } && qc[4] is { Kind: QuickCmd.Kind.Water, Value: 250 }
          && qc[5] is { Kind: QuickCmd.Kind.Theme, Arg: "neon" } && qc[6].Kind == QuickCmd.Kind.Hide
          && QuickCmd.Parse("").Kind == QuickCmd.Kind.None && QuickCmd.Parse("t abc").Kind == QuickCmd.Kind.Unknown
          && QuickCmd.Parse("catat").Kind == QuickCmd.Kind.Unknown && QuickCmd.Parse("minum 5").Kind == QuickCmd.Kind.Unknown && QuickCmd.Parse("tema pelangi").Kind == QuickCmd.Kind.Unknown && QuickCmd.Parse("xyz").Kind == QuickCmd.Kind.Unknown;
// perf overlay: real nvidia-smi line from laptop RTX 3050 (power [N/A] in other data), metric selection, line builder
var smi = PerfFormat.ParseSmi("32, 405, 810, 50, 645, 6144, 8.86, 20, P5, [N/A], 0x0000000000000001");
var smiNa = PerfFormat.ParseSmi("5, 210, 405, 41, 300, 6144, [N/A]");
var vals = new System.Collections.Generic.Dictionary<string, string> { ["cpu"] = "12%", ["cputemp"] = "56°C", ["gpu"] = "32%", ["gputemp"] = "50°C", ["vram"] = "0.65/6.00 GB", ["ram"] = "9.1/15.7 GB" };
var composed = PerfFormat.Compose(PerfFormat.Items("cpu,cputemp,gpu,vram,bogus"), vals);
miscOk = miscOk && smi is { Util: 32, Gr: 405, Mem: 810, Temp: 50, MemUsedMb: 645, MemTotalMb: 6144, Power: 8.86 } && smiNa is { Power: null, Util: 5 } && PerfFormat.ParseSmi("rusak") == null && PerfFormat.ParseSmi(null) == null
          && smi.MemUtil == 20 && smi.PState == "P5" && smi.Fan == null && PerfFormat.ThrottleText(smi.Throttle) == "tidak" && PerfFormat.ThrottleText("0x4") == "daya" && PerfFormat.ThrottleText("0x44") == "suhu" && PerfFormat.ThrottleText("zz") == null && smiNa.PState == null
          && PerfFormat.Mhz(2020.4) == "2.02 GHz" && PerfFormat.Mhz(810) == "810 MHz" && PerfFormat.Mhz(null) == null
          && composed.Count == 3 && composed[0] == ("CPU", "12%  56°C") && composed[1] == ("GPU", "32%") && composed[2] == ("VRAM", "0.65/6.00 GB")
          && PerfFormat.Compose(new System.Collections.Generic.HashSet<string>(), vals).Count == 0 && PerfFormat.WithItem("cpu", "gpu", true) == "cpu,gpu" && PerfFormat.WithItem("cpu,gpu", "cpu", false) == "gpu"
          && QuickCmd.Parse("perf").Kind == QuickCmd.Kind.Perf && QuickCmd.Parse("bt").Kind == QuickCmd.Kind.Bt
          && QuickCmd.Parse("tools").Kind == QuickCmd.Kind.Toolbox && QuickCmd.Parse("buka tools").Kind == QuickCmd.Kind.Toolbox && QuickCmd.Parse("alat").Kind == QuickCmd.Kind.Toolbox;
miscOk = miscOk && QuickCmd.Parse("= 12*5").Value == 60 && QuickCmd.Parse("2+3*4").Value == 14 && QuickCmd.Parse("(1+2)*3").Value == 9 && QuickCmd.Parse("2^3^2").Value == 512
          && QuickCmd.Parse("-4+10").Value == 6 && QuickCmd.Parse("10/4").Arg == "2.5" && QuickCmd.Parse("1/0").Kind == QuickCmd.Kind.Unknown && QuickCmd.Parse("(1+2").Kind == QuickCmd.Kind.Unknown
          && QuickCmd.Parse("5 km mi") is { Kind: QuickCmd.Kind.Calc } km && km.Arg == "5 km = 3.106856 mi" && Math.Abs(QuickCmd.Parse("100 c f").Value - 212) < 1e-9 && Math.Abs(QuickCmd.Parse("2 gb to mb").Value - 2048) < 1e-9
          && QuickCmd.Parse("5 km kg").Kind == QuickCmd.Kind.Unknown && QuickCmd.Parse("5 km").Kind == QuickCmd.Kind.Unknown
          && QuickCmd.Parse("buka Monitor") is { Kind: QuickCmd.Kind.Open, Arg: "monitor" } && QuickCmd.Parse("buka").Kind == QuickCmd.Kind.Unknown;
// voltage from LibreHardwareMonitor data.json: tree Sensor > computer > hardware > "Voltages" group > "1,052 V" leaf (ID locale decimal comma)
var lhm = ("{'Text':'Sensor','Children':[{'Text':'NITRO','Children':["
  + "{'Text':'Intel Core 5 210H','Children':[{'Text':'Voltages','Children':[{'Text':'Core #1 VID','Value':'0,850 V','Children':[]},{'Text':'CPU Core','Value':'0,912 V','Children':[]}]}]},"
  + "{'Text':'NVIDIA GeForce RTX 3050 6GB Laptop GPU','Children':[{'Text':'Voltages','Children':[{'Text':'GPU Core','Value':'0.725 V','Children':[]}]},{'Text':'Clocks','Children':[{'Text':'GPU Core','Value':'405 MHz','Children':[]}]}]}]}]}").Replace('\'', '"');
var lv = PerfFormat.ParseLhmVolts(lhm);
miscOk = miscOk && lv.Cpu is { } cvv && Math.Abs(cvv - 0.912) < 1e-9 && lv.Gpu is { } gvv && Math.Abs(gvv - 0.725) < 1e-9
          && PerfFormat.ParseLhmVolts("bukan json") == (null, null) && PerfFormat.ParseLhmVolts("{'Text':'x','Children':[]}".Replace('\'', '"')) == (null, null)
          && PerfFormat.Compose(PerfFormat.Items("fps,cpu"), new System.Collections.Generic.Dictionary<string, string> { ["fps"] = "143", ["cpu"] = "12%" }) is [("FPS", "143"), ("CPU", "12%")];
{
    var now0 = new DateTime(2026, 11, 7, 12, 0, 0, DateTimeKind.Local);
    long U(int daysAgo) => new DateTimeOffset(now0.ToUniversalTime()).ToUnixTimeSeconds() - daysAgo * 86400L;
    var log = new[] { new PlayEntry(U(1), "A", "X", 100), new PlayEntry(U(2), "a", "x", 50), new PlayEntry(U(3), "B", "X", 400), new PlayEntry(U(10), "C", "Y", 900), new PlayEntry(U(20), "C", "Y", 900) };
    var s7 = PlayStats.TopSongs(log, now0, 7, 5); var s30 = PlayStats.TopSongs(log, now0, 30, 5); var a7 = PlayStats.TopArtists(log, now0, 7, 5);
    var rt = PlayStats.FromLine(PlayStats.ToLine(new PlayEntry(5, "Ju\tdul", "Ar\ntis", 31)));
    miscOk = miscOk && s7.Count == 2 && s7[0].Name == "A" && s7[0].Plays == 2 && s7[1].Name == "B"   // A played 2x (case-insensitive), B 1x
        && s30[0].Name == "C" && s30[0].Plays == 2 && s30[1].Name == "A" && a7.Count == 1 && a7[0].Plays == 3 && a7[0].Sec == 550
        && rt != null && rt.Title == "Ju dul" && rt.Artist == "Ar tis" && rt.Sec == 31 && PlayStats.FromLine("rusak") == null && PlayStats.FromLine("1\t2\tx\t") == null;
}
// Spotify ad: template in title slot + artist "Spotify" (real data in playlog), real song excluded
miscOk = miscOk && MediaFilter.IsAd("Spotify.exe", "Dengarkan musik bebas iklan.", "Spotify") && MediaFilter.IsAd(null, "Dengarkan musik bebas iklan.", "Spotify")
        && MediaFilter.IsAd("Spotify.exe", "Advertisement", "") && MediaFilter.IsAd("Spotify.exe", "Spotify", "")
        && !MediaFilter.IsAd("Spotify.exe", "Hello!My World!!", "fhána") && !MediaFilter.IsAd("chrome.exe", "Advertisement", "") && !MediaFilter.IsAd("Spotify.exe", "Advertisement", "Some Band") && !MediaFilter.IsAd(null, "", "")
        && MediaFilter.IsAd(null, "Lagu-lagu cinta terbaik.", "100 Greatest Love Songs") && MediaFilter.IsAd(null, "DENGARKAN SEKARANG", "Filtr Indonesia")
        && MediaFilter.ShortSpotifyAd("Spotify.exe", TimeSpan.FromSeconds(30)) && !MediaFilter.ShortSpotifyAd("Spotify.exe", TimeSpan.FromSeconds(200)) && !MediaFilter.ShortSpotifyAd("chrome.exe", TimeSpan.FromSeconds(30));
// pill line by time of day
{
    var pr = ("Ashar", new DateTime(2026, 11, 7, 15, 12, 0));
    miscOk = miscOk && IdleContext.Compose(new DateTime(2026, 11, 7, 7, 0, 0), "27°C · Cerah", pr, 500, 2, "x") == "27°C · Cerah · Ashar 15.12"
        && IdleContext.Compose(new DateTime(2026, 11, 7, 7, 0, 0), null, null, 500, 2, "x") == null
        && IdleContext.Compose(new DateTime(2026, 11, 7, 11, 0, 0), "c", pr, 500, 2, "x") == "2 tugas hari ini"
        && IdleContext.Compose(new DateTime(2026, 11, 7, 11, 0, 0), "c", pr, 500, 0, "x") == null
        && IdleContext.Compose(new DateTime(2026, 11, 7, 16, 0, 0), "c", pr, 750, 2, "x") == "Ashar 15.12 · Minum 750 ml lagi"
        && IdleContext.Compose(new DateTime(2026, 11, 7, 21, 0, 0), "c", pr, 750, 2, "Besok: Libur") == "Besok: Libur"
        && IdleContext.Compose(new DateTime(2026, 11, 7, 21, 0, 0), "c", pr, 750, 2, null) == null;
}
// pill show/hide: Want(fs, snooze, snoozePeek, peek, mini, ghost, notifForced, fsMusic, activityHide)
miscOk = miscOk && PillVisibility.Want(false, false, false, false, false, false, false, false, false)   // normal state: show
    && !PillVisibility.Want(true, false, false, false, false, false, false, false, false)               // fullscreen: hide
    && PillVisibility.Want(true, false, false, true, false, false, false, false, false)                 // fullscreen + peeking: show
    && PillVisibility.Want(true, false, false, false, true, false, false, false, false)                 // fullscreen with mini clock: show
    && PillVisibility.Want(true, false, false, false, false, false, true, false, false)                 // notification forces show
    && PillVisibility.Want(true, false, false, false, false, false, false, true, false)                 // music in fullscreen
    && !PillVisibility.Want(false, true, false, false, false, false, false, false, false)              // hidden by user
    && !PillVisibility.Want(false, true, false, true, false, false, false, false, false)               // hidden without snoozePeek: peek does not show
    && PillVisibility.Want(false, true, true, true, false, false, false, false, false)                 // hidden with peek (right-click): show while peeking
    && !PillVisibility.Want(false, false, false, false, false, false, false, false, true)              // activity mode without activity: hide
    && PillVisibility.Want(false, false, false, true, false, false, false, false, true)                // ...but show while peeking
    && !PillVisibility.Want(false, false, false, false, false, true, true, true, false)                // Alt held overrides everything
    && PillVisibility.Want(false, true, false, false, false, false, true, false, false);               // hidden but has notification: show
miscOk = miscOk && QuickCmd.Parse("kunci").Kind == QuickCmd.Kind.Lock && QuickCmd.Parse("Tidur").Kind == QuickCmd.Kind.Sleep && QuickCmd.Parse("gelap").Kind == QuickCmd.Kind.Dark && QuickCmd.Parse("light").Kind == QuickCmd.Kind.Light
          && QuickCmd.Parse("wifi off") is { Kind: QuickCmd.Kind.Wifi, Value: 0 } && QuickCmd.Parse("wifi") is { Kind: QuickCmd.Kind.Wifi, Value: -1 } && QuickCmd.Parse("bluetooth nyala") is { Kind: QuickCmd.Kind.Bluetooth, Value: 1 }
          && QuickCmd.Parse("wifi maybe").Kind == QuickCmd.Kind.Unknown && QuickCmd.Parse("bt").Kind == QuickCmd.Kind.Bt;
miscOk = miscOk && ProcGuard.CanKill("notepad++", @"C:\Program Files\Notepad++\notepad++.exe") && !ProcGuard.CanKill("svchost", @"C:\Windows\System32\svchost.exe") && !ProcGuard.CanKill("explorer", @"c:\windows\explorer.exe")
          && !ProcGuard.CanKill("zaxlet", @"D:\x\ZaxLet.exe") && !ProcGuard.CanKill("System", null) && !ProcGuard.CanKill("x", "");
Console.WriteLine(miscOk ? "MISC OK" : $"MISC GAGAL {AccentColor.FromAbgr(unchecked((int)0xFFD77800))}");
if (!miscOk) fail++;

// Self-check AiTaskParse parser: worker JSON (BOM/truncated), DEAD status, stage, verdict, and tokens
{
    var wJson = "\uFEFF{\"name\":\"scope1\",\"repo\":\"toy\",\"state\":\"SELESAI\",\"phase\":\"selesai\",\"model\":\"m\",\"timeoutMin\":8,\"startedAt\":\"2026-11-17T10:00:00+07:00\",\"updatedAt\":\"2026-11-17T10:02:00+07:00\",\"pid\":21092,\"detail\":[\"VONIS: OK\"]}";
    var w = AiTaskParse.ParseWorker(wJson);
    var wTitle = AiTaskParse.ParseWorker("{\"name\":\"aud-x\",\"state\":\"BERJALAN\",\"title\":\"Ringkas fitur\",\"group\":\"Audit ZaxLet\"}");
    bool wrkOk = w != null && w.Name == "scope1" && w.Repo == "toy" && w.State == "SELESAI" && w.TimeoutMin == 8 && w.Pid == 21092 && w.Title == "" && w.Group == ""
        && wTitle != null && wTitle.Title == "Ringkas fitur" && wTitle.Group == "Audit ZaxLet"
        && AiTaskParse.ParseWorker("{\"name\":\"x\",\"sta") == null
        && AiTaskParse.ParseWorker("{\"name\":\"x\"}") == null;

    var now = new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.FromHours(7));
    var wRun = new WorkerInfo("a", "r", "BERJALAN", "Hydrogen bekerja", "m", 8, now.AddMinutes(-10), now.AddMinutes(-5), 123, Array.Empty<string>());
    var wStale = wRun with { Updated = now.AddMinutes(-19) };
    var wDone = wRun with { State = "SELESAI" };
    var wBad = wRun with { State = "MASALAH" };
    bool effOk = AiTaskParse.Effective(wRun, now, _ => false) == "MATI"
        && AiTaskParse.Effective(wRun, now, _ => true) == "BERJALAN"
        && AiTaskParse.Effective(wStale, now, _ => true) == "MATI"
        && AiTaskParse.Effective(wDone, now, _ => false) == "SELESAI"
        && AiTaskParse.Effective(wBad, now, _ => false) == "MASALAH";

    bool stgOk = AiTaskParse.Stage("menyiapkan worktree") == 1
        && AiTaskParse.Stage("Hydrogen bekerja") == 2
        && AiTaskParse.Stage("memeriksa hasil (build dan tes)") == 3
        && AiTaskParse.Stage("reviewer (gemini-4-argon-medium) membaca diff") == 4
        && AiTaskParse.Stage("apa saja") == 0;

    bool verOk = AiTaskParse.Verdict(new[] { "x", "VONIS: OK" }) == "OK"
        && AiTaskParse.Verdict(new[] { "VONIS: PERIKSA (reviewer gagal)" }) == "PERIKSA"
        && AiTaskParse.Verdict(new[] { "tidak ada" }) == null
        && AiTaskParse.Verdict(new[] { "1. a\n2. b\nVONIS: OK" }) == "OK"
        && AiTaskParse.Verdict(new[] { "x\nVONIS: PERIKSA (reviewer gagal)" }) == "PERIKSA"
        && AiTaskParse.Verdict(new[] { "kalimat bukan VONIS: OK di tengah" }) == null;

    bool tokOk = AiTaskParse.Tokens(new[] { "File berubah:", " M clamp.go", "Durasi: 42 s; token: 33610", "Reviewer (x) - durasi: 54 s; token: 22136" }) == 33610
        && AiTaskParse.Tokens(new[] { "File berubah:" }) == 0;

    bool kindOk = AiTaskParse.Kind("aud-app-svc") == "audit"
        && AiTaskParse.Kind("audit-x") == "audit"
        && AiTaskParse.Kind("ver-capture") == "verify"
        && AiTaskParse.Kind("verify-x") == "verify"
        && AiTaskParse.Kind("zax-aiusage") == "other"
        && AiTaskParse.Kind("Aud-X") == "audit";

    bool descOk = AiTaskParse.Describe(wRun with { Title = "  Judul kustom  " }) == "Judul kustom"
        && AiTaskParse.Describe(wRun with { Name = "aud-app-svc", Title = "" }) == "Audit · app svc"
        && AiTaskParse.Describe(wRun with { Name = "ver-capture", Title = "" }) == "Verify · capture"
        && AiTaskParse.Describe(wRun with { Name = "zax-aiusage", Title = "" }) == "zax aiusage";

    bool gkOk = AiTaskParse.GroupKey(wRun with { Group = "  Tugas A  ", Repo = "repo1", Name = "n1" }) == "Tugas A"
        && AiTaskParse.GroupKey(wRun with { Group = "  ", Repo = "repo1", Name = "n1" }) == "repo1"
        && AiTaskParse.GroupKey(wRun with { Group = "", Repo = "", Name = "n1" }) == "n1";

    bool aiOk = wrkOk && effOk && stgOk && verOk && tokOk && kindOk && descOk && gkOk;
    Console.WriteLine(aiOk ? "AITASK OK" : $"AITASK GAGAL wrk={wrkOk} eff={effOk} stg={stgOk} ver={verOk} tok={tokOk} kind={kindOk} desc={descOk} gk={gkOk}");
    if (!aiOk) fail++;
}

// Self-check AiTaskScan scanner: worker JSON (order, BOM, corrupt file, 1-hour window)
{
    var tmp = Path.Combine(Path.GetTempPath(), "zx-aiscan-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    try
    {
        var utf8Bom = new System.Text.UTF8Encoding(true);
        var nowOff = new DateTimeOffset(2026, 11, 17, 14, 0, 0, TimeSpan.FromHours(7));
        string WJson(string name, string state, DateTimeOffset upd, int pid) =>
            $"{{\"name\":\"{name}\",\"repo\":\"r\",\"state\":\"{state}\",\"phase\":\"p\",\"model\":\"m\",\"timeoutMin\":8,\"startedAt\":\"{upd.AddMinutes(-5):O}\",\"updatedAt\":\"{upd:O}\",\"pid\":{pid},\"detail\":[]}}";

        var wDir = Path.Combine(tmp, "workers");
        Directory.CreateDirectory(wDir);
        File.WriteAllText(Path.Combine(wDir, "a.json"), WJson("A", "BERJALAN", nowOff.AddMinutes(-2), 111), utf8Bom);
        File.WriteAllText(Path.Combine(wDir, "b.json"), WJson("B", "SELESAI", nowOff.AddMinutes(-10), 112), utf8Bom);
        File.WriteAllText(Path.Combine(wDir, "c.json"), WJson("C", "SELESAI", nowOff.AddHours(-2), 113), utf8Bom);
        File.WriteAllText(Path.Combine(wDir, "d.json"), WJson("D", "BERJALAN", nowOff.AddMinutes(-1), 222), utf8Bom);
        File.WriteAllText(Path.Combine(wDir, "e.json"), WJson("E", "BERJALAN", nowOff.AddHours(-2), 333), utf8Bom);
        File.WriteAllText(Path.Combine(wDir, "bad.json"), "{\"name\":\"x\",\"sta", utf8Bom);
        File.WriteAllText(Path.Combine(wDir, "note.txt"), "abaikan");

        var rows = AiTaskScan.Workers(wDir, nowOff, pid => pid == 111);
        var emptyRows = AiTaskScan.Workers(Path.Combine(tmp, "tidak-ada"), nowOff, _ => false);
        bool workersOk = rows.Count == 3
            && rows[0].Info.Name == "A" && rows[0].State == "BERJALAN"
            && rows[1].Info.Name == "D" && rows[1].State == "MATI"
            && rows[2].Info.Name == "B" && rows[2].State == "SELESAI"
            && emptyRows.Count == 0;

        WorkerRow MkRow(string name, string state, string phase, DateTimeOffset started) =>
            new(new WorkerInfo(name, "r", state, phase, "m", 8, started, started, 1, Array.Empty<string>()), state);

        var p1 = AiTaskScan.PageOne(new System.Collections.Generic.List<WorkerRow>
        {
            MkRow("s2", "BERJALAN", "Hydrogen bekerja", nowOff),
            MkRow("s4", "BERJALAN", "reviewer membaca diff", nowOff),
            MkRow("s3", "BERJALAN", "memeriksa hasil", nowOff),
            MkRow("done", "SELESAI", "selesai", nowOff),
        }, 2);
        var p2 = AiTaskScan.PageOne(new System.Collections.Generic.List<WorkerRow>
        {
            MkRow("run1", "BERJALAN", "Hydrogen bekerja", nowOff),
            MkRow("d1", "SELESAI", "selesai", nowOff),
            MkRow("d2", "SELESAI", "selesai", nowOff),
            MkRow("d3", "SELESAI", "selesai", nowOff),
        }, 2);
        var p3 = AiTaskScan.PageOne(new System.Collections.Generic.List<WorkerRow>
        {
            MkRow("late", "BERJALAN", "Hydrogen bekerja", nowOff.AddMinutes(-1)),
            MkRow("early", "BERJALAN", "Hydrogen bekerja", nowOff.AddMinutes(-5)),
        }, 2);
        bool pageOneOk = p1.Shown.Count == 2 && p1.Shown[0].Info.Name == "s4" && p1.Shown[1].Info.Name == "s3" && p1.MoreRunning == 1
            && p2.Shown.Count == 2 && p2.Shown[0].Info.Name == "run1" && p2.Shown[1].Info.Name == "d1" && p2.MoreRunning == 0
            && p3.Shown.Count == 2 && p3.Shown[0].Info.Name == "early" && p3.Shown[1].Info.Name == "late";

        WorkerRow MkGrpRow(string name, string repo, string group, string state, DateTimeOffset started) =>
            new(new WorkerInfo(name, repo, state, "p", "m", 8, started, started, 1, Array.Empty<string>(), "", group), state);

        var grps = AiTaskScan.Groups(new System.Collections.Generic.List<WorkerRow>
        {
            MkGrpRow("aud-1", "repo-a", "Audit ZaxLet", "SELESAI", nowOff.AddMinutes(-30)),
            MkGrpRow("ver-1", "repo-a", "audit zaxlet", "BERJALAN", nowOff.AddMinutes(-20)),
            MkGrpRow("aud-2", "repo-a", "Audit ZaxLet", "BERJALAN", nowOff.AddMinutes(-10)),
            MkGrpRow("zax-1", "repo-b", "", "SELESAI", nowOff.AddMinutes(-2)),
            MkGrpRow("zax-2", "repo-b", "", "MATI", nowOff.AddMinutes(-5)),
            MkGrpRow("solo", "", "", "SELESAI", DateTimeOffset.MinValue),
        });
        bool groupsOk = grps.Count == 3
            && grps[0].Title == "repo-b" && grps[0].Rows.Count == 2 && grps[0].Rows[0].Info.Name == "zax-1" && grps[0].Rows[1].Info.Name == "zax-2"
            && grps[1].Title == "Audit ZaxLet" && grps[1].Rows.Count == 3 && grps[1].Rows[0].Info.Name == "aud-2" && grps[1].Rows[1].Info.Name == "ver-1" && grps[1].Rows[2].Info.Name == "aud-1"
            && grps[2].Title == "solo" && grps[2].Rows.Count == 1 && grps[2].Rows[0].Info.Name == "solo";

        bool scanOk = workersOk && pageOneOk && groupsOk;
        Console.WriteLine(scanOk ? "AISCAN OK" : $"AISCAN GAGAL w={workersOk} p1={pageOneOk} grp={groupsOk}");
        if (!scanOk) fail++;
    }
    finally
    {
        try { Directory.Delete(tmp, true); } catch { }
    }
}

// Self-check quota exhaustion projection (BurnRate)
{
    var t0 = new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.FromHours(7));
    var pExhaust = BurnRate.Project(new[] { new BurnSample(t0, 20), new BurnSample(t0.AddMinutes(10), 30), new BurnSample(t0.AddMinutes(20), 40) }, TimeSpan.FromHours(2));
    bool exhaustOk = pExhaust.HasData && pExhaust.WillExhaust && Math.Abs(pExhaust.RatePerHour - 60) < 1e-6 && BurnRate.Format(pExhaust) == "Habis ±1 jam lagi";

    var pSafe = BurnRate.Project(new[] { new BurnSample(t0, 10), new BurnSample(t0.AddMinutes(15), 15), new BurnSample(t0.AddMinutes(30), 20) }, TimeSpan.FromHours(2));
    bool safeOk = pSafe.HasData && !pSafe.WillExhaust && BurnRate.Format(pSafe) == "Aman";

    var pFew = BurnRate.Project(new[] { new BurnSample(t0, 10), new BurnSample(t0.AddMinutes(20), 30) }, TimeSpan.FromHours(2));
    var pShort = BurnRate.Project(new[] { new BurnSample(t0, 10), new BurnSample(t0.AddMinutes(4), 20), new BurnSample(t0.AddMinutes(8), 30) }, TimeSpan.FromHours(2));
    var pFlat = BurnRate.Project(new[] { new BurnSample(t0, 20), new BurnSample(t0.AddMinutes(10), 20), new BurnSample(t0.AddMinutes(20), 20) }, TimeSpan.FromHours(2));
    // near-zero rate: TimeSpan.FromHours used to overflow and break AI tab rendering
    var pTiny = BurnRate.Project(new[] { new BurnSample(t0, 20), new BurnSample(t0.AddMinutes(10), 20.0000000001), new BurnSample(t0.AddMinutes(20), 20.0000000002) }, TimeSpan.FromHours(2));
    bool fewOk = !pFew.HasData && !pShort.HasData && !pFlat.HasData && BurnRate.Format(pFew) == "" && !pTiny.WillExhaust;

    var samples = new System.Collections.Generic.List<BurnSample>();
    DateTimeOffset? lastReset = null;
    var r1 = t0.AddHours(2);
    BurnRate.Record(samples, t0, 20, r1, ref lastReset);
    BurnRate.Record(samples, t0.AddMinutes(10), 35, r1, ref lastReset);
    BurnRate.Record(samples, t0.AddMinutes(20), 50, r1, ref lastReset);
    bool beforeDrop = BurnRate.Project(samples, TimeSpan.FromHours(2)).HasData;
    BurnRate.Record(samples, t0.AddMinutes(30), 10, r1, ref lastReset); // Pct dropped sharply -> clear
    bool afterDrop = samples.Count == 1 && !BurnRate.Project(samples, TimeSpan.FromHours(2)).HasData;
    BurnRate.Record(samples, t0.AddMinutes(40), 15, r1, ref lastReset);
    BurnRate.Record(samples, t0.AddMinutes(50), 20, r1.AddHours(5), ref lastReset); // reset window changed -> clear
    bool afterReset = samples.Count == 1;
    bool dropOk = beforeDrop && afterDrop && afterReset;

    bool burnOk = exhaustOk && safeOk && fewOk && dropOk;
    Console.WriteLine(burnOk ? "BURN OK" : $"BURN GAGAL exh={exhaustOk} safe={safeOk} few={fewOk} drop={dropOk}");
    if (!burnOk) fail++;
}

// ---- labeled reminders ----
{
    var now = new DateTime(2026, 11, 21, 14, 0, 0);
    bool a = ReminderLogic.TryParse("15:30 rapat tim", now, out var d1, out var l1) && d1 == new DateTime(2026, 11, 21, 15, 30, 0) && l1 == "rapat tim";
    bool b = ReminderLogic.TryParse("13.05 makan", now, out var d2, out _) && d2 == new DateTime(2026, 11, 22, 13, 5, 0);   // already passed = tomorrow
    bool c = ReminderLogic.TryParse("20m jemuran", now, out var d3, out var l3) && d3 == now.AddMinutes(20) && l3 == "jemuran";
    bool bad = !ReminderLogic.TryParse("25:00 x", now, out _, out _) && !ReminderLogic.TryParse("15:30", now, out _, out _) && !ReminderLogic.TryParse("abc x", now, out _, out _);
    var items = new System.Collections.Generic.List<ReminderItem> {
        new() { Label = "depan", DueAt = now.AddMinutes(5) }, new() { Label = "baru lewat", DueAt = now.AddSeconds(-30) },
        new() { Label = "terlambat", DueAt = now.AddHours(-3) }, new() { Label = "basi", DueAt = now.AddHours(-20) } };
    var (rem, dueList) = ReminderLogic.EvaluateDue(items, now, TimeSpan.FromHours(12), TimeSpan.FromMinutes(2));
    bool ev = rem.Count == 1 && dueList.Count == 2 && !dueList[0].IsLate && dueList[1].IsLate;   // "stale" discarded silently
    bool ok = a && b && c && bad && ev;
    Console.WriteLine(ok ? "REMIND OK" : $"REMIND GAGAL a={a} b={b} c={c} bad={bad} ev={ev}");
    if (!ok) fail++;
}

// Self-check AI slots migration, swapping, and quota window picking
{
    string s1 = null, s2 = "antigravity";
    AiSlots.MigrateLegacy(ref s1, ref s2, claudeOn: true, codexOn: true);
    bool mig1 = s1 == "claude" && s2 == "antigravity";

    string s1b = "", s2b = "antigravity";
    AiSlots.MigrateLegacy(ref s1b, ref s2b, claudeOn: false, codexOn: true);
    bool mig2 = s1b == "antigravity" && s2b == "off";

    string s1c = null, s2c = "codex";
    AiSlots.MigrateLegacy(ref s1c, ref s2c, claudeOn: true, codexOn: false);
    bool mig3 = s1c == "claude" && s2c == "off";

    string sw1 = "claude", sw2 = "antigravity";
    AiSlots.SetSlot1(ref sw1, ref sw2, "antigravity");
    bool swap1 = sw1 == "antigravity" && sw2 == "claude";

    AiSlots.SetSlot2(ref sw1, ref sw2, "antigravity");
    bool swap2 = sw1 == "claude" && sw2 == "antigravity";

    AiSlots.SetSlot2(ref sw1, ref sw2, "off");
    bool solo = sw1 == "claude" && sw2 == "off";

    var now = new DateTimeOffset(2026, 11, 27, 1, 0, 0, TimeSpan.FromHours(7));
    var agyWins = new[]
    {
        new QuotaWindow { Label = "Gemini · weekly", Pct = 4, Reset = now.AddDays(5) },
        new QuotaWindow { Label = "Gemini · 5h", Pct = 18, Reset = now.AddHours(3) },
    };
    var p5h = AiSlots.PickQuotaWindow(agyWins, false, "5h", now);
    var pWk = AiSlots.PickQuotaWindow(agyWins, false, "weekly", now);
    var expiredWins = new[]
    {
        new QuotaWindow { Label = "5-hour", Pct = 99, Reset = now.AddMinutes(-10) },
        new QuotaWindow { Label = "Weekly", Pct = 50, Reset = now.AddDays(2) },
    };
    var pExp = AiSlots.PickQuotaWindow(expiredWins, true, "5h", now);
    bool winOk = p5h?.Label == "Gemini · 5h" && pWk?.Label == "Gemini · weekly" && pExp?.Label == "Weekly";

    bool ok = mig1 && mig2 && mig3 && swap1 && swap2 && solo && winOk;
    Console.WriteLine(ok ? "AISLOTS OK" : $"AISLOTS GAGAL m1={mig1} m2={mig2} m3={mig3} s1={swap1} s2={swap2} solo={solo} win={winOk}");
    if (!ok) fail++;
}

// Self-check Antigravity internal conversations -> worker rows & merge order
{
    var now = new DateTimeOffset(2026, 11, 27, 1, 30, 0, TimeSpan.FromHours(7));
    string json = $@"{{
      ""conversations"": [
        {{ ""id"": ""c1"", ""metadata"": {{ ""createTime"": ""{now.AddMinutes(-10):O}"" }}, ""annotations"": {{ ""title"": ""Fix AI Tab"" }}, ""state"": {{ ""runState"": ""RUN_STATE_RUNNING"", ""updateTime"": ""{now.AddMinutes(-1):O}"" }} }},
        {{ ""id"": ""c2"", ""metadata"": {{ ""createTime"": ""{now.AddMinutes(-40):O}"", ""parentConversationId"": ""c1"" }}, ""state"": {{ ""summary"": ""Audit helper subagent"", ""runState"": ""RUN_STATE_CANCELLING"", ""updateTime"": ""{now.AddMinutes(-2):O}"" }} }},
        {{ ""id"": ""c3"", ""metadata"": {{ ""createTime"": ""{now.AddHours(-3):O}"" }}, ""annotations"": {{ ""title"": ""Old chat"" }}, ""state"": {{ ""runState"": ""RUN_STATE_IDLE"", ""updateTime"": ""{now.AddHours(-2):O}"" }} }},
        {{ ""id"": ""c4"", ""metadata"": {{ ""createTime"": ""{now.AddMinutes(-20):O}"" }}, ""annotations"": {{ ""title"": ""Recent idle"" }}, ""state"": {{ ""runState"": ""RUN_STATE_IDLE"", ""updateTime"": ""{now.AddMinutes(-15):O}"" }} }}
      ]
    }}";
    var parsed = AiTaskParse.ParseAgyConversations(json);
    var parents = new System.Collections.Generic.Dictionary<string, string> { ["c1"] = "Fix AI Tab" };
    var agyRows = AiTaskParse.AgyEntriesToWorkers(parsed, now, parents);
    bool agyOk = parsed.Count == 4 && agyRows.Count == 3
        && agyRows[0].State == "BERJALAN" && agyRows[0].Info.Repo == "AGY"
        && agyRows[1].State == "BERJALAN" && agyRows[1].Info.Phase == "membatalkan" && agyRows[1].Info.Repo == "AGY sub" && agyRows[1].Info.Group == "Fix AI Tab"
        && agyRows[2].State == "SELESAI" && agyRows[2].Info.Name == "Recent idle";

    var deadCli = new WorkerRow(new WorkerInfo("cli-dead", "zaxlet", "MATI", "mati", "m", 8, now.AddMinutes(-5), now.AddMinutes(-5), 1, Array.Empty<string>()), "MATI");
    var merged = AiTaskScan.MergeWorkers(new[] { deadCli }, agyRows);
    bool mergeOk = merged.Count == 4 && merged[0].State == "BERJALAN" && merged[1].State == "BERJALAN" && merged[2].State == "MATI" && merged[3].State == "SELESAI";

    bool ok = agyOk && mergeOk;
    Console.WriteLine(ok ? "AGYWORKERS OK" : $"AGYWORKERS GAGAL agy={agyOk} merge={mergeOk}");
    if (!ok) fail++;
}

// Self-check manual image resolution + crop/stretch
{
    bool d1 = ImageResize.TryResolveDimensions(4000, 3000, 1080, 1080, out int rw1, out int rh1) && rw1 == 1080 && rh1 == 1080;
    bool d2 = ImageResize.TryResolveDimensions(4000, 2000, 1000, null, out int rw2, out int rh2) && rw2 == 1000 && rh2 == 500;
    bool d3 = ImageResize.TryResolveDimensions(4000, 2000, null, 500, out int rw3, out int rh3) && rw3 == 1000 && rh3 == 500;
    bool d4 = !ImageResize.TryResolveDimensions(4000, 2000, null, null, out _, out _);
    bool dimOk = d1 && d2 && d3 && d4;

    bool asp1 = !ImageResize.AspectDiffers(4000, 3000, 800, 600);
    bool asp2 = !ImageResize.AspectDiffers(1000, 750, 333, 250);
    bool asp3 = ImageResize.AspectDiffers(4000, 3000, 1080, 1080);
    bool aspOk = asp1 && asp2 && asp3;

    var c1 = ImageResize.ComputeCenterCrop(200, 100, 100, 100);
    var c2 = ImageResize.ComputeCenterCrop(100, 200, 200, 100);
    bool cropRectOk = c1 == new CropRect(50, 0, 100, 100) && c2 == new CropRect(0, 75, 100, 50);

    // 20x10 image: red left/right edges (x < 5 or x >= 15), blue center (5 <= x < 15)
    int sw = 20, sh = 10, sStride = sw * 4;
    var src = new byte[sStride * sh];
    for (int y = 0; y < sh; y++)
    {
        for (int x = 0; x < sw; x++)
        {
            int idx = y * sStride + x * 4;
            bool center = x >= 5 && x < 15;
            src[idx] = center ? (byte)255 : (byte)0;       // B
            src[idx + 1] = 0;                               // G
            src[idx + 2] = center ? (byte)0 : (byte)255;   // R
            src[idx + 3] = 255;
        }
    }
    var cropped = ImageResize.ResizeBgr32(src, sw, sh, sStride, 10, 10, ImageFitMode.Crop);
    var stretched = ImageResize.ResizeBgr32(src, sw, sh, sStride, 10, 10, ImageFitMode.Stretch);
    var upscaled = ImageResize.ResizeBgr32(src, sw, sh, sStride, 40, 20, ImageFitMode.Crop);
    bool cropPxOk = cropped.Length == 10 * 10 * 4 && cropped[0] == 255 && cropped[2] == 0 && cropped[9 * 4] == 255 && cropped[9 * 4 + 2] == 0;
    bool stretchPxOk = stretched.Length == 10 * 10 * 4 && stretched[0] == 0 && stretched[2] == 255 && stretched[9 * 4] == 0 && stretched[9 * 4 + 2] == 255;
    bool upOk = upscaled.Length == 40 * 20 * 4;

    bool ok = dimOk && aspOk && cropRectOk && cropPxOk && stretchPxOk && upOk;
    Console.WriteLine(ok ? "IMAGERESIZE OK" : $"IMAGERESIZE GAGAL dim={dimOk} asp={aspOk} rect={cropRectOk} cropPx={cropPxOk} strPx={stretchPxOk} up={upOk}");
    if (!ok) fail++;
}

// Self-check Antigravity session summary aggregation
{
    long tToday = 1_700_000_000;
    long tWeek = tToday - 2 * 86400;
    long tMonth = tToday - 5 * 86400;
    var sess1 = new (long Ts, long Tok)[] { (tToday - 3600, 100), (tToday + 10, 250), (tToday + 20, 150) }; // spans yesterday & today
    var sess2 = new (long Ts, long Tok)[] { (tMonth + 100, 500) };                                        // month only
    var sess3 = new (long Ts, long Tok)[] { (tMonth - 100, 999) };                                        // older than month & week
    var sum = AiSlots.AggregateAgySessions(new[] { sess1, sess2, sess3 }, tToday, tWeek, tMonth);
    var emptySum = AiSlots.AggregateAgySessions(Array.Empty<(long, long)[]>(), tToday, tWeek, tMonth);
    bool ok = sum.HasData
        && sum.Today == new AgyPeriodStats(1, 2, 400)
        && sum.Week == new AgyPeriodStats(1, 3, 500)
        && sum.Month == new AgyPeriodStats(2, 4, 1000)
        && !emptySum.HasData && emptySum.Today.Sessions == 0 && emptySum.Month.Tokens == 0;
    Console.WriteLine(ok ? "AGYSTATS OK" : $"AGYSTATS GAGAL today={sum.Today} week={sum.Week} month={sum.Month}");
    if (!ok) fail++;
}

// Tools window: pure text, developer and data operations
{
    bool Throws(Action a) { try { a(); return false; } catch (FormatException) { return true; } }
    string N(string s) => s.Replace("\r\n", "\n");
    var cases = new (string Name, bool Ok)[]
    {
        ("case", ToolOps.ChangeCase("hello World_XMLParser 2", "snake") == "hello_world_xml_parser_2" && ToolOps.ChangeCase("make me Camel", "camel") == "makeMeCamel" && ToolOps.ChangeCase("don't STOP", "Title") == "Don't Stop"),
        // decomposed accents (letter + separate combining mark) stay with their letter; written as escapes
        // because this project runs with invariant globalization, where Normalize() does nothing
        ("case-nfd", new[] { ("snake", "e\u0301cole_e\u0301te\u0301"), ("kebab", "e\u0301cole-e\u0301te\u0301"), ("camel", "e\u0301coleE\u0301te\u0301"), ("Pascal", "E\u0301coleE\u0301te\u0301") }
            .All(c => ToolOps.ChangeCase("E\u0301cole E\u0301te\u0301", c.Item1) == c.Item2)),
        ("slug", ToolOps.Slug("  Judul Skripsi: Bab 1!  ") == "judul-skripsi-bab-1"),
        ("diff", N(ToolOps.Diff("a\nb\nc", "a\nc\nd")) == "  a\n- b\n  c\n+ d"),
        ("lines", N(ToolOps.UniqueLines("b\na\nb")) == "b\na" && N(ToolOps.SortLines("b\nA\nc", true)) == "c\nb\nA"),
        ("base64", ToolOps.Base64(ToolOps.Base64("halo ✓", false), true) == "halo ✓" && Throws(() => ToolOps.Base64("!!!", true))),
        ("hash", ToolOps.Hash("abc", "SHA-256") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"),
        ("jwt", ToolOps.Jwt("eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIn0.").Contains("\"sub\": \"1\"") && Throws(() => ToolOps.Jwt("abc"))),
        ("timestamp", ToolOps.Timestamp("0").Contains("1970-01-01 00:00:00Z") && ToolOps.Timestamp("1700000000000").Contains("Unix (s):  1700000000")),
        ("base", N(ToolOps.NumberBase("ff", "HEX")).StartsWith("DEC: 255\nHEX: FF\nBIN: 11111111") && Throws(() => ToolOps.NumberBase("2", "BIN"))),
        ("pxrem", N(ToolOps.PxRem("24px", "16")).StartsWith("24px = 1.5rem")),
        ("color", ToolOps.Color("#fff", "#000").Contains("21.00:1") && ToolOps.Color("#FF0000", "").Contains("hsl(0, 100%, 50%)") && Throws(() => ToolOps.Color("red", ""))),
        ("json", ToolOps.Json("{\"a\":[1,2,],}", true) == "{\"a\":[1,2]}" && Throws(() => ToolOps.Json("{", false))),
        ("csv", ToolOps.Json(ToolOps.CsvToJson("a;b\n\"x;1\";\"say \"\"hi\"\"\""), true) == "[{\"a\":\"x;1\",\"b\":\"say \\\"hi\\\"\"}]"),
        ("jsoncsv", N(ToolOps.JsonToCsv("[{\"a\":1,\"b\":\"x,y\"},{\"b\":null,\"c\":true}]")) == "a,b,c\n1,\"x,y\",\n,,true"),
        ("stats", ToolOps.Stats("2 4 4 4 5 5 7 9", false).Contains(": 5") && ToolOps.Stats("1,5;2,5", true).Contains(": 4")),
        ("pages", string.Join(",", ToolOps.Pages("3,1, 4-6", 6)) == "3,1,4,5,6" && string.Join(",", ToolOps.Pages("3-1", 3)) == "3,2,1" && Throws(() => ToolOps.Pages("7", 6)) && Throws(() => ToolOps.Pages("", 6))),
        ("date", ToolOps.DateSpan("2026-12-07", "13/12/2026").Contains(": 5") && ToolOps.DateSpan("2026-12-07", "2026-12-13").Contains(" 6 ") && Throws(() => ToolOps.DateSpan("kemarin", ""))),
        ("count", ToolOps.Count("Satu dua. Tiga!\n\nEmpat").Contains(": 4")),
        ("password", ToolOps.Password("20", false).Split('\n')[0].Trim().Length == 20 && Throws(() => ToolOps.Password("2", false))),
    };
    foreach (var c in cases)
        if (!c.Ok) { Console.WriteLine($"TOOLOPS GAGAL: {c.Name}"); fail++; }
    if (Array.TrueForAll(cases, c => c.Ok)) Console.WriteLine($"TOOLOPS OK ({cases.Length})");
}


// Phone-server rules, YouTube/Spotify window allow-list and update signature
{
    static byte[] Ext(ulong v) { var b = new byte[8]; System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(b, v); return b; }
    System.Net.IPAddress ip(string s) => System.Net.IPAddress.Parse(s);
    string tmp = Path.Combine(Path.GetTempPath(), "zx-sig-" + Guid.NewGuid().ToString("N"));
    File.WriteAllBytes(tmp, new byte[] { 1, 2, 3, 4, 5 });
    using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
    var pu = ec.ExportParameters(false);
    var blob = new byte[72]; System.Text.Encoding.ASCII.GetBytes("ECS1").CopyTo(blob, 0); blob[4] = 32;
    pu.Q.X.CopyTo(blob, 8); pu.Q.Y.CopyTo(blob, 40);
    byte[] sig; using (var fs = File.OpenRead(tmp)) sig = ec.SignData(fs, System.Security.Cryptography.HashAlgorithmName.SHA256);
    var badSig = (byte[])sig.Clone(); badSig[10] ^= 1;
    File.WriteAllBytes(tmp, new byte[] { 1, 2, 3, 4, 6 });
    bool tamperedRejected = !UpdateCheck.VerifySignature(tmp, sig, blob);
    File.WriteAllBytes(tmp, new byte[] { 1, 2, 3, 4, 5 });
    bool goodOk = UpdateCheck.VerifySignature(tmp, sig, blob), badRejected = !UpdateCheck.VerifySignature(tmp, badSig, blob), shortRejected = !UpdateCheck.VerifySignature(tmp, new byte[63], blob);
    File.Delete(tmp);

    var cases = new (string Name, bool Ok)[]
    {
        ("webhosts", WebHosts.IsAllowed("https://www.youtube.com/watch?v=x") && WebHosts.IsAllowed("https://open.spotify.com/") && WebHosts.IsAllowed("https://accounts.google.com/x") && WebHosts.IsAllowed("about:blank")
                     && WebHosts.IsAllowed("https://web.whatsapp.com/") && WebHosts.IsAllowed("https://mmg.whatsapp.net/x")
                     && !WebHosts.IsAllowed("https://evilwhatsapp.com/") && !WebHosts.IsAllowed("http://web.whatsapp.com/")
                     && !WebHosts.IsAllowed("https://evilgoogle.com/") && !WebHosts.IsAllowed("https://google.com.evil.net/") && !WebHosts.IsAllowed("http://www.youtube.com/") && !WebHosts.IsAllowed("file:///C:/x") && !WebHosts.IsAllowed(null)),
        ("local", ShareRules.IsLocal(ip("192.168.1.5")) && ShareRules.IsLocal(ip("10.0.0.1")) && ShareRules.IsLocal(ip("172.16.0.1")) && ShareRules.IsLocal(ip("172.31.255.1")) && ShareRules.IsLocal(ip("100.64.0.1")) && ShareRules.IsLocal(ip("100.127.1.1")) && ShareRules.IsLocal(ip("::ffff:192.168.0.2")) && ShareRules.IsLocal(ip("127.0.0.1"))
                  && !ShareRules.IsLocal(ip("8.8.8.8")) && !ShareRules.IsLocal(ip("172.32.0.1")) && !ShareRules.IsLocal(ip("100.128.0.1")) && !ShareRules.IsLocal(ip("2001:db8::1"))),
        ("uploadname", ShareRules.SafeUploadName(@"..\..\x.txt") == "x.txt" && ShareRules.SafeUploadName("a/b/c.png") == "c.png" && ShareRules.SafeUploadName("") == "file" && ShareRules.SafeUploadName(null) == "file" && !ShareRules.SafeUploadName("a:b*c?.txt").Any(ch => Path.GetInvalidFileNameChars().Contains(ch))),
        ("wslen", ShareRules.WsLength(5, null, 100) == 5 && ShareRules.WsLength(126, new byte[] { 1, 0 }, 1000) == 256 && ShareRules.WsLength(126, new byte[] { 0xFF, 0xFF }, 1000) == -1
                 && ShareRules.WsLength(127, Ext(70000), 1 << 20) == 70000 && ShareRules.WsLength(127, Ext(1UL << 40), 1 << 20) == -1 && ShareRules.WsLength(127, Ext(0x8000000000000000UL), long.MaxValue) == -1 && ShareRules.WsLength(127, Ext(ulong.MaxValue), 1 << 20) == -1),
        ("signature", goodOk && tamperedRejected && badRejected && shortRejected),
    };
    foreach (var c in cases)
        if (!c.Ok) { Console.WriteLine($"SHARE/WEB/SIG GAGAL: {c.Name}"); fail++; }
    if (Array.TrueForAll(cases, c => c.Ok)) Console.WriteLine($"SHARE/WEB/SIG OK ({cases.Length})");
}

// Multi-monitor Per-Monitor V2 DPI layout (R4)
{
    var r100 = IslandLayout.ComputeWindowRect(0, 0, 1920, 0, 1920, 1.0, 100, 0, 640, true);
    var r125 = IslandLayout.ComputeWindowRect(0, 0, 1920, 0, 1920, 1.25, 100, 0, 640, true);
    var r150 = IslandLayout.ComputeWindowRect(1920, 0, 2560, 1920, 4480, 1.5, 100, 0, 640, true);
    var rLeft = IslandLayout.ComputeWindowRect(-1920, 0, 1920, -1920, 0, 1.0, 100, 0, 640, false);
    var rClamp = IslandLayout.ComputeWindowRect(-1920, 0, 1920, -1920, 0, 1.25, 100, -600, 640, true);
    bool ok = r100.PxWidth == 720 && r100.PxLeft == 600
        && r125.PxWidth == 900 && r125.PxLeft == 510
        && r150.PxWidth == 1080 && r150.PxLeft == 1920 + 1280 - 540
        && rLeft.PxLeft == -960 - rLeft.PxWidth / 2 && rLeft.PxTop == 0
        && rClamp.PxLeft >= -1920 - 60;
    Console.WriteLine(ok ? "ISLANDLAYOUT OK" : $"ISLANDLAYOUT GAGAL r100={r100} r125={r125} r150={r150} rLeft={rLeft}");
    if (!ok) fail++;
}

// Pin button auto-close guard (R1)
{
    bool ok = PillVisibility.ShouldAutoClose(false, false, false, false)
        && !PillVisibility.ShouldAutoClose(true, false, false, false)
        && !PillVisibility.ShouldAutoClose(false, true, false, false)
        && !PillVisibility.ShouldAutoClose(false, false, true, false)
        && !PillVisibility.ShouldAutoClose(false, false, false, true);
    bool pinned = false;
    for (int i = 0; i < 20; i++)
    {
        bool open = true;
        if (!open) pinned = !pinned;
    }
    ok &= !pinned;
    Console.WriteLine(ok ? "PINBUTTON OK" : "PINBUTTON GAGAL");
    if (!ok) fail++;
}

// True fullscreen vs maximized windowed app (R2)
{
    int framed = FullscreenCheck.WS_CAPTION | FullscreenCheck.WS_THICKFRAME;
    int popup = FullscreenCheck.WS_POPUP;
    bool maxWithTaskbar = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1032, 0, 0, 1920, 1080, framed, true, "Chrome_WidgetWin_1");
    bool maxAutoHide = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1080, 0, 0, 1920, 1080, framed, true, "Chrome_WidgetWin_1");
    bool maxCustomChrome = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1080, 0, 0, 1920, 1080, 0, true, "ApplicationFrameWindow");
    bool stretchedFramed = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1080, 0, 0, 1920, 1080, framed, false, "Notepad");
    bool borderlessFs = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1080, 0, 0, 1920, 1080, popup, false, "UnrealWindow");
    bool f11Browser = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1080, 0, 0, 1920, 1080, popup, true, "Chrome_WidgetWin_1");
    bool secondMonFs = FullscreenCheck.IsTrueFullscreen(-1920, 0, 0, 1080, -1920, 0, 0, 1080, popup, false, "UnityWndClass");
    bool secondMonMax = FullscreenCheck.IsTrueFullscreen(-1920, 0, 0, 1080, -1920, 0, 0, 1080, framed, true, "CabinetWClass");
    bool desktop = FullscreenCheck.IsTrueFullscreen(0, 0, 1920, 1080, 0, 0, 1920, 1080, popup, false, "Progman");
    bool ok = !maxWithTaskbar && !maxAutoHide && !maxCustomChrome && !stretchedFramed
        && borderlessFs && f11Browser && secondMonFs && !secondMonMax && !desktop;
    Console.WriteLine(ok ? "FULLSCREEN OK" : "FULLSCREEN GAGAL");
    if (!ok) fail++;
}

// Shelf drag-enter stability (R6)
{
    int switches = 0;
    bool open = false, clip = false;
    string tab = "music";
    for (int i = 0; i < 20; i++)
    {
        if (PillVisibility.ShouldSwitchTabForFileDrag(open, tab, clip))
        {
            switches++;
            open = true; tab = "shelf"; clip = false;
        }
    }
    bool ok = switches == 1
        && PillVisibility.ShouldSwitchTabForFileDrag(false, "shelf", false)
        && PillVisibility.ShouldSwitchTabForFileDrag(true, "music", false)
        && PillVisibility.ShouldSwitchTabForFileDrag(true, "shelf", true)
        && !PillVisibility.ShouldSwitchTabForFileDrag(true, "shelf", false)
        && !PillVisibility.ShouldSkipSelect(false, "music", "music")
        && PillVisibility.ShouldSkipSelect(true, "shelf", "shelf")
        && !PillVisibility.ShouldSkipSelect(true, "music", "shelf");
    Console.WriteLine(ok ? "SHELFDRAG OK" : $"SHELFDRAG GAGAL switches={switches}");
    if (!ok) fail++;
}

// Settings text input & city search guard (R14)
{
    bool ok = SettingsInputGuard.ShouldDeferRender(true)
        && !SettingsInputGuard.ShouldDeferRender(false)
        && !SettingsInputGuard.ShouldCommitOnBlur(false, false)
        && !SettingsInputGuard.ShouldCommitOnBlur(true, true)
        && SettingsInputGuard.ShouldCommitOnBlur(true, false)
        && !SettingsInputGuard.ShouldTriggerSearch(false, "Jakarta")
        && !SettingsInputGuard.ShouldTriggerSearch(true, "   ")
        && SettingsInputGuard.ShouldTriggerSearch(true, "Jakarta");
    Console.WriteLine(ok ? "SETTINGSINPUT OK" : "SETTINGSINPUT GAGAL");
    if (!ok) fail++;
}

// Discord status for new user vs disconnected session (R9)
{
    L.Init("id");
    var dNew = DiscordStatus.Describe(false, false, false, false, false, "", "", "");
    var dRun = DiscordStatus.Describe(false, false, false, true, false, "", "", "");
    var dVoice = DiscordStatus.Describe(true, true, true, true, true, "General", "Budi", "");
    var dIdle = DiscordStatus.Describe(true, true, true, true, false, "", "", "");
    var dDisc = DiscordStatus.Describe(true, false, true, false, false, "", "", "");
    bool ok = dNew.Text == "Discord tidak berjalan" && !dNew.IsDisconnected && !dNew.IsConnected
        && dRun.Text == "Discord berjalan" && !dRun.IsDisconnected
        && dVoice.Text == "Voice: General  ·  Budi" && dVoice.IsConnected
        && dIdle.Text == "Tidak sedang di voice channel" && dIdle.IsConnected
        && dDisc.Text == "Terputus" && dDisc.IsDisconnected;
    Console.WriteLine(ok ? "DISCORDSTATUS OK" : $"DISCORDSTATUS GAGAL new={dNew.Text} run={dRun.Text} disc={dDisc.Text}");
    if (!ok) fail++;
}

// Shelf multi-file selection and missing-file skip (R7)
{
    var sel = new[] { @"C:\a.txt", @"C:\missing.txt", @"C:\b.txt" };
    var (v1, m1) = ShelfDrag.BuildDropList(sel, @"C:\a.txt", p => p != @"C:\missing.txt");
    var (v2, m2) = ShelfDrag.BuildDropList(sel, @"C:\other.txt", _ => true);
    var (v3, m3) = ShelfDrag.BuildDropList(new[] { @"C:\gone.txt" }, @"C:\gone.txt", _ => false);
    bool ok = v1.Count == 2 && v1[0] == @"C:\a.txt" && v1[1] == @"C:\b.txt" && m1.Count == 1 && m1[0] == @"C:\missing.txt"
        && v2.Count == 1 && v2[0] == @"C:\other.txt" && m2.Count == 0
        && v3.Count == 0 && m3.Count == 1;
    Console.WriteLine(ok ? "SHELFSELECT OK" : "SHELFSELECT GAGAL");
    if (!ok) fail++;
}

// Media remaining vs total duration format (R8)
{
    bool ok = MediaFilter.FormatTrackRight(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(185), false) == "-2:20"
        && MediaFilter.FormatTrackRight(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(185), true) == "3:05"
        && MediaFilter.FormatTrackRight(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(185), false) == "-0:00"
        && MediaFilter.FormatTrackRight(TimeSpan.FromSeconds(10), TimeSpan.Zero, false) == "";
    Console.WriteLine(ok ? "MEDIATIME OK" : "MEDIATIME GAGAL");
    if (!ok) fail++;
}

// Multi-result city geocoding parser (R13)
{
    string json = "{\"results\":[{\"name\":\"Bandung\",\"admin1\":\"Jawa Barat\",\"country\":\"Indonesia\",\"latitude\":-6.9175,\"longitude\":107.6191},{\"name\":\"Bandung\",\"country\":\"Malaysia\",\"latitude\":1.5,\"longitude\":103.5}]}";
    var hits = LocationParse.ParseCities(json);
    var empty = LocationParse.ParseCities("{\"results\":[]}");
    var bad = LocationParse.ParseCities("bukan json");
    bool ok = hits.Count == 2
        && hits[0].Display == "Bandung, Jawa Barat, Indonesia"
        && hits[1].Display == "Bandung, Malaysia"
        && empty.Count == 0 && bad.Count == 0;
    Console.WriteLine(ok ? "LOCATION OK" : $"LOCATION GAGAL count={hits.Count}");
    if (!ok) fail++;
}

// Extended Open-Meteo weather fields & icon (R10)
{
    var wjExt = "{\"current\":{\"temperature_2m\":28.5,\"apparent_temperature\":31.2,\"relative_humidity_2m\":74,\"wind_speed_10m\":12.4,\"weather_code\":2},\"hourly\":{\"time\":[\"2026-11-06T10:00\"],\"precipitation_probability\":[35]}}";
    var wExt = WeatherParse.Read(wjExt, new DateTime(2026, 11, 6, 9, 30, 0));
    bool ok = wExt != null && Math.Abs(wExt.FeelsLike - 31.2) < 1e-6 && wExt.Humidity == 74 && Math.Abs(wExt.WindKmh - 12.4) < 1e-6
        && WeatherParse.Icon(0) == "\uE706" && WeatherParse.Icon(95) == "\uE945";
    Console.WriteLine(ok ? "WEATHEREXT OK" : "WEATHEREXT GAGAL");
    if (!ok) fail++;
}

// Recurring reminders next occurrence, sleep-safe no-burst, disabled, restart (R16)
{
    var mon = new DateTime(2026, 12, 7, 10, 0, 0); // Monday
    var nextSame = ReminderLogic.NextOccurrence(mon, 15, 30, new[] { 1, 3 });
    var nextWed = ReminderLogic.NextOccurrence(mon, 8, 0, new[] { 1, 3 });
    var nextDaily = ReminderLogic.NextOccurrence(new DateTime(2026, 12, 7, 22, 0, 0), 7, 0, Array.Empty<int>());

    var rec = new ReminderItem
    {
        Label = "Minum vitamin", Recurring = true, Enabled = true, Hour = 8, Minute = 0,
        Days = new System.Collections.Generic.List<int> { 1, 3 },
        DueAt = new DateTime(2026, 12, 7, 8, 0, 0)
    };
    var dis = new ReminderItem
    {
        Label = "Off", Recurring = true, Enabled = false, Hour = 8, Minute = 0,
        DueAt = new DateTime(2026, 12, 7, 8, 0, 0)
    };
    var (rem1, due1) = ReminderLogic.EvaluateDue(new[] { rec, dis }, new DateTime(2026, 12, 7, 9, 0, 0), TimeSpan.FromHours(12), TimeSpan.FromMinutes(2));
    // Re-evaluating later same day must not burst/re-fire
    var (rem2, due2) = ReminderLogic.EvaluateDue(rem1, new DateTime(2026, 12, 7, 9, 5, 0), TimeSpan.FromHours(12), TimeSpan.FromMinutes(2));

    bool ok = nextSame == new DateTime(2026, 12, 7, 15, 30, 0)
        && nextWed == new DateTime(2026, 12, 9, 8, 0, 0)
        && nextDaily == new DateTime(2026, 12, 8, 7, 0, 0)
        && rem1.Count == 2 && due1.Count == 1 && due1[0].Item.Label == "Minum vitamin"
        && rem1[0].DueAt == new DateTime(2026, 12, 9, 8, 0, 0)
        && rem2.Count == 2 && due2.Count == 0;
    Console.WriteLine(ok ? "RECURRING OK" : $"RECURRING GAGAL same={nextSame} wed={nextWed} d1={due1.Count} d2={due2.Count}");
    if (!ok) fail++;
}

// uBlock extension manifest directory resolver
{
    var tmpUb = Path.Combine(Path.GetTempPath(), "zx-ub-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmpUb);
    try
    {
        bool miss = WebHosts.FindExtensionManifestDir(tmpUb) == null;
        var sub = Path.Combine(tmpUb, "uBOLite");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "manifest.json"), "{}");
        bool nested = WebHosts.FindExtensionManifestDir(tmpUb) == sub;
        File.WriteAllText(Path.Combine(tmpUb, "manifest.json"), "{}");
        bool root = WebHosts.FindExtensionManifestDir(tmpUb) == tmpUb;
        bool ok = miss && nested && root && WebHosts.FindExtensionManifestDir(Path.Combine(tmpUb, "missing")) == null;
        Console.WriteLine(ok ? "UBLOCKPACK OK" : "UBLOCKPACK GAGAL");
        if (!ok) fail++;
    }
    finally
    {
        try { Directory.Delete(tmpUb, true); } catch { }
    }
}

// Claude subagent scanner: active vs stale vs done vs >24h & privacy (R17)
{
    var tmpSub = Path.Combine(Path.GetTempPath(), "zx-sub-" + Guid.NewGuid().ToString("N"));
    var subDir = Path.Combine(tmpSub, "projects", "D--AI-PROJECT-ZaxLet", "sess1", "subagents");
    Directory.CreateDirectory(subDir);
    try
    {
        var now = DateTimeOffset.UtcNow;
        // 1) Active: finished=false & recent mtime (1m ago)
        var p1 = Path.Combine(subDir, "agent-a1.meta.json");
        var j1 = Path.Combine(subDir, "agent-a1.jsonl");
        File.WriteAllText(p1, "{\"agentType\":\"research\",\"description\":\"Audit auth\",\"model\":\"claude-sonnet-4\",\"finished\":false}");
        File.WriteAllText(j1, "{\"type\":\"assistant\",\"message\":\"SECRET_PROMPT_DO_NOT_LEAK\"}\n");
        File.SetLastWriteTimeUtc(p1, now.AddMinutes(-1).UtcDateTime);
        File.SetLastWriteTimeUtc(j1, now.AddMinutes(-1).UtcDateTime);

        // 2) Stale: finished=false (or missing) & >5m idle -> SELESAI
        var p2 = Path.Combine(subDir, "agent-a2.meta.json");
        File.WriteAllText(p2, "{\"agentType\":\"Explore\",\"description\":\"Stale task\",\"model\":\"claude-haiku-4\"}");
        File.SetLastWriteTimeUtc(p2, now.AddMinutes(-12).UtcDateTime);

        // 3) Finished=true even if recent -> SELESAI
        var p3 = Path.Combine(subDir, "agent-a3.meta.json");
        File.WriteAllText(p3, "{\"agentType\":\"Plan\",\"description\":\"Done task\",\"model\":\"claude-opus-4\",\"finished\":true}");
        File.SetLastWriteTimeUtc(p3, now.AddSeconds(-20).UtcDateTime);

        // 4) Too old (>24h) -> excluded
        var p4 = Path.Combine(subDir, "agent-a4.meta.json");
        File.WriteAllText(p4, "{\"agentType\":\"old\",\"description\":\"Ancient\",\"finished\":false}");
        File.SetLastWriteTimeUtc(p4, now.AddHours(-26).UtcDateTime);

        var rows = AiTaskScan.ClaudeSubagents(tmpSub, now);
        bool ok = rows.Count == 3
            && rows.Any(r => r.Info.Name == "Audit auth" && r.State == "BERJALAN" && r.Info.Model == "claude-sonnet-4" && r.Info.Phase == "sub" && !string.Join(" ", r.Info.Detail).Contains("SECRET_PROMPT"))
            && rows.Any(r => r.Info.Name == "Stale task" && r.State == "SELESAI")
            && rows.Any(r => r.Info.Name == "Done task" && r.State == "SELESAI")
            && !rows.Any(r => r.Info.Name == "Ancient");
        Console.WriteLine(ok ? "SUBAGENT OK" : $"SUBAGENT GAGAL count={rows.Count}");
        if (!ok) fail++;
    }
    finally
    {
        try { Directory.Delete(tmpSub, true); } catch { }
    }
}

// Multi-monitor simultaneous island helpers (R3)
{
    var off = IslandLayout.SecondaryMonitorIndices(3, 0, false);
    var on = IslandLayout.SecondaryMonitorIndices(3, 1, true);
    var single = IslandLayout.SecondaryMonitorIndices(1, 0, true);
    var bounds = new[] { (0, 0, 1920, 1080), (-1920, 0, 0, 1080) };
    int p0 = IslandLayout.PickMonitorForPoint(500, 500, bounds);
    int p1 = IslandLayout.PickMonitorForPoint(-300, 200, bounds);
    bool ok = off.Length == 0 && single.Length == 0
        && on.Length == 2 && on[0] == 0 && on[1] == 2
        && p0 == 0 && p1 == 1;
    Console.WriteLine(ok ? "MULTIMONITOR OK" : "MULTIMONITOR GAGAL");
    if (!ok) fail++;
}

// Docked island layout for top, bottom, left, right + DPI + negative coords + edge snap (R5)
{
    var rTop = IslandLayout.ComputeDockedRect("top", 0, 0, 1920, 1080, 0, 0, 1920, 1032, 1.0, 100, 0, 220, 36, true);
    var rBot = IslandLayout.ComputeDockedRect("bottom", 0, 0, 1920, 1080, 0, 0, 1920, 1032, 1.0, 100, 0, 220, 36, true);
    var rLeft = IslandLayout.ComputeDockedRect("left", -1920, 0, 1920, 1080, -1920, 40, 0, 1080, 1.25, 100, 0, 220, 36, true);
    var rRight = IslandLayout.ComputeDockedRect("right", 0, 0, 1920, 1080, 0, 0, 1920, 1032, 1.5, 100, 0, 220, 36, true);

    bool edgeOk = IslandLayout.IsCursorAtDockEdge("bottom", 960, 1031, 0, 0, 1920, 1080, 1032, 3)
        && IslandLayout.IsCursorAtDockEdge("left", -1919, 500, -1920, 0, 0, 1080, 1080, 3)
        && IslandLayout.IsCursorAtDockEdge("right", 1919, 500, 0, 0, 1920, 1080, 1032, 3)
        && IslandLayout.SnapDockEdge(960, 1010, 0, 0, 1920, 1032) == "bottom"
        && IslandLayout.SnapDockEdge(20, 500, 0, 0, 1920, 1032) == "left";

    bool ok = rTop.PxTop == 0
        && rBot.PxTop + rBot.PxHeight == 1032
        && rLeft.PxLeft == -1920 && rLeft.PxTop >= 40 - rLeft.PxHeight / 2
        && rRight.PxLeft + rRight.PxWidth == 1920
        && edgeOk;
    Console.WriteLine(ok ? "ISLANDDOCK OK" : $"ISLANDDOCK GAGAL bot={rBot.PxTop + rBot.PxHeight} left={rLeft.PxLeft} right={rRight.PxLeft + rRight.PxWidth} edge={edgeOk}");
    if (!ok) fail++;
}

// R20: UDP AES-GCM round-trip + tamper/replay rejection, per-IP rate limiter, PcInput default-off gate
{
    var tok = "tok1234567890";
    var pkt1 = ShareRules.EncryptUdpPacket(tok, 1, new byte[] { 1, 2, 3, 4 });
    long lastSeq = 0;
    bool dec1 = ShareRules.TryDecryptUdpPacket(tok, ref lastSeq, pkt1, out var out1) && out1.SequenceEqual(new byte[] { 1, 2, 3, 4 }) && lastSeq == 1;
    bool replay = ShareRules.TryDecryptUdpPacket(tok, ref lastSeq, pkt1, out _); // must reject replay seq <= lastSeq
    var tampered = (byte[])pkt1.Clone();
    tampered[^1] ^= 0xFF;
    bool tamper = ShareRules.TryDecryptUdpPacket(tok, ref lastSeq, tampered, out _);

    var ip = System.Net.IPAddress.Parse("192.168.1.99");
    ShareRules.ResetAuthFailures(ip);
    for (int k = 0; k < 10; k++) ShareRules.RecordAuthFailure(ip, 1000);
    bool limited = ShareRules.IsRateLimited(ip, 2000);
    bool expired = !ShareRules.IsRateLimited(ip, 70_000);
    ShareRules.ResetAuthFailures(ip);

    bool gateOff = !ShareRules.CanControlPc(false) && ShareRules.CanControlPc(true);

    // blocked device changing parameter d must stay rejected; unblocked devices stay allowed
    var devs = new[] { ("hp-a", "192.168.1.5", true), ("hp-b", "192.168.1.5", false), ("hp-c", "192.168.1.6", false) };
    bool blkOk = ShareRules.IsDeviceBlocked("hp-a", "192.168.1.5", devs)
        && ShareRules.IsDeviceBlocked("hp-a", "192.168.1.9", devs)
        && ShareRules.IsDeviceBlocked("hp-spoof", "192.168.1.5", devs)
        && ShareRules.IsDeviceBlocked("", "192.168.1.5", devs)
        && !ShareRules.IsDeviceBlocked("hp-b", "192.168.1.5", devs)
        && !ShareRules.IsDeviceBlocked("hp-c", "192.168.1.6", devs)
        && !ShareRules.IsDeviceBlocked("hp-new", "192.168.1.7", devs);

    bool ok = dec1 && !replay && !tamper && limited && expired && gateOff && blkOk;
    Console.WriteLine(ok ? "R20CONNECT OK" : $"R20CONNECT GAGAL dec={dec1} rep={replay} tamp={tamper} lim={limited} exp={expired} gate={gateOff} blk={blkOk}");
    if (!ok) fail++;
}

// Batch A features: NetDns, ClipboardSmart, LiveActivity
{
    bool dnsOk = NetDns.IsValidIpv4("1.1.1.1") && !NetDns.IsValidIpv4("999.1.1.1") && !NetDns.IsValidIpv4("::1")
        && NetDns.IsSafeAdapterName("Wi-Fi") && !NetDns.IsSafeAdapterName("Wi-Fi\" & calc");

    var u = ClipboardSmart.Detect("https://github.com/Zaxel98/ZaxLet");
    var c = ClipboardSmart.Detect("#ff8800");
    var j = ClipboardSmart.Detect("{\"a\":1}");
    var b64 = ClipboardSmart.Detect("aGVsbG8gd29ybGQ=");
    var ts = ClipboardSmart.Detect("1700000000");
    var jwt = ClipboardSmart.Detect("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.sig");
    bool smartOk = u?.IsUrl == true
        && c?.Run() == "rgb(255, 136, 0)"
        && j?.Label == "Pretty JSON" && j.Run().Contains('\n')
        && b64?.Run() == "hello world"
        && ts?.Label == "Tanggal"
        && jwt?.Label == "Decode JWT" && jwt.Run().Contains("\"123\"");

    LiveActivity.Clear();
    LiveActivity.Update("""{"id":"b1","title":"Build","text":"Compiling","pct":45,"ttl":60}""");
    var liveCur = LiveActivity.Current();
    bool liveOk = liveCur != null && LiveActivity.Format(liveCur) == "Build · Compiling · 45%" && LiveActivity.Badge(liveCur) == "45%";
    LiveActivity.Update("""{"id":"b2","title":"Train","text":"Epoch 1","ttl":60}""");
    liveOk &= LiveActivity.Badge(LiveActivity.Current()) == "Train";
    LiveActivity.Update("""{"id":"b3","title":"VeryLongTitleHere","ttl":60}""");
    liveOk &= LiveActivity.Badge(LiveActivity.Current()) == "VeryLongTit…";
    LiveActivity.Clear();
    liveOk &= LiveActivity.Current() == null;

    bool ok = dnsOk && smartOk && liveOk;
    Console.WriteLine(ok ? "BATCH_A OK" : $"BATCH_A GAGAL dns={dnsOk} smart={smartOk} live={liveOk}");
    if (!ok) fail++;
}

// Batch B features: DiskAnalyzer, PortLockTools, ScrollStitch, BgRemove.NormalizeMask, VoiceDictation
{
    bool diskOk = DiskAnalyzer.FormatSize(0) == "0 B"
        && DiskAnalyzer.FormatSize(1536) == "1.5 KB"
        && DiskAnalyzer.FormatSize(1024 * 1024) == "1.0 MB"
        && DiskAnalyzer.FormatSize(1024L * 1024 * 1024, "MB") == "1024 MB";
    var tmpDir = Path.Combine(Path.GetTempPath(), "zaxlet-disk-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmpDir);
    try
    {
        File.WriteAllBytes(Path.Combine(tmpDir, "a.bin"), new byte[100]);
        var sub = Directory.CreateDirectory(Path.Combine(tmpDir, "sub")).FullName;
        File.WriteAllBytes(Path.Combine(sub, "b.bin"), new byte[250]);
        var (items, total) = DiskAnalyzer.ScanTop(tmpDir, 10);
        diskOk &= total == 350 && items.Count == 2 && items[0].Name == "sub" && items[0].Bytes == 250 && items[0].Files == 1;
    }
    finally { try { Directory.Delete(tmpDir, true); } catch { } }
    var runs = NtfsMftScanner.ParseDataRuns(new byte[] { 0x11, 0x10, 0x20, 0x11, 0x05, 0xF0, 0x00 }, 0);
    var fixRec = new byte[1024];
    fixRec[4] = 48; fixRec[6] = 3;
    fixRec[48] = 0x55; fixRec[49] = 0xAA;
    fixRec[50] = 0x11; fixRec[51] = 0x22;
    fixRec[52] = 0x33; fixRec[53] = 0x44;
    fixRec[510] = 0x55; fixRec[511] = 0xAA;
    fixRec[1022] = 0x55; fixRec[1023] = 0xAA;
    bool fixOk = NtfsMftScanner.ApplyFixup(fixRec, 512) && fixRec[510] == 0x11 && fixRec[1022] == 0x33;
    diskOk &= runs.Count == 2 && runs[0] == (0x20, 0x10) && runs[1] == (0x20 - 0x10, 0x05) && fixOk;

    var ports = PortLockTools.ListListeningPorts();
    var filtered = PortLockTools.FilterPorts(new[]
    {
        new PortLockTools.PortEntry(8080, "127.0.0.1", 100, "node"),
        new PortLockTools.PortEntry(5432, "127.0.0.1", 200, "postgres"),
    }, "node");
    var (enLock, enFile) = ExplorerLockWatch.ParseLockDialog("File In Use", new[] { "The action can't be completed because the file is open in VLC media player", "clip.mp4", "Try Again", "Cancel" });
    var (idLock, idFile) = ExplorerLockWatch.ParseLockDialog("File Sedang Digunakan", new[] { "Tindakan tidak dapat diselesaikan karena file terbuka di Notepad", "catatan.txt", "Coba lagi" });
    bool portOk = ports != null && filtered.Count == 1 && filtered[0].Port == 8080
        && enLock && enFile == "clip.mp4" && idLock && idFile == "catatan.txt";

    var prev = Enumerable.Range(0, 60).Select(i => (ulong)(i + 1)).ToArray();
    var next = Enumerable.Range(25, 60).Select(i => (ulong)(i + 1)).ToArray();
    bool stitchOk = ScrollStitch.FindOverlap(prev, next) == 35 && ScrollStitch.FindOverlap(prev, prev) == 60;

    var norm = BgRemove.NormalizeMask(new[] { 0f, 5f, 10f });
    bool bgOk = norm.Length == 3 && norm[0] == 0f && Math.Abs(norm[1] - 0.5f) < 0.001f && norm[2] == 1f;

    var wavBytes = VoiceDictation.WriteWav(new byte[320]);
    bool voiceOk = wavBytes.Length == 44 + 320 && wavBytes[0] == (byte)'R' && wavBytes[8] == (byte)'W'
        && VoiceDictation.CleanTranscript("  [BLANK_AUDIO]  halo\n  dunia  ") == "halo dunia";

    var tmpRoot = Path.GetTempPath();
    diskOk &= NtfsMftScanner.IsSafeOutFile(Path.Combine(tmpRoot, "zaxlet-mft-" + new string('a', 32) + ".bin"))
        && !NtfsMftScanner.IsSafeOutFile(Path.Combine(tmpRoot, "evil.bin"))
        && !NtfsMftScanner.IsSafeOutFile(@"C:\Windows\System32\zaxlet-mft-" + new string('a', 32) + ".bin")
        && !NtfsMftScanner.IsSafeOutFile(Path.Combine(tmpRoot, "sub", "zaxlet-mft-" + new string('a', 32) + ".bin"));

    bool ok = diskOk && portOk && stitchOk && bgOk && voiceOk;
    Console.WriteLine(ok ? "BATCH_B OK" : $"BATCH_B GAGAL disk={diskOk} port={portOk} stitch={stitchOk} bg={bgOk} voice={voiceOk}");
    if (!ok) fail++;
}

// Self-check task manager: tree walk, real sampling against a child process we own, startup state, services
{
    ProcRow Row(int pid, int ppid, int min) => new(pid, ppid, "x", "", 0, 0, 0, 0, 1, 0, false, new DateTime(2026, 1, 1).AddMinutes(min));
    var tree = TaskActions.Descendants(10, new[] { Row(10, 1, 5), Row(11, 10, 6), Row(12, 11, 7), Row(13, 10, 1) });   // 13 predates its "parent": reused PID
    bool treeOk = tree.Count == 2 && tree.Contains(11) && tree.Contains(12);

    using var sampler = new TaskSampler();
    using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
    child.BeginOutputReadLine();
    System.Threading.Thread.Sleep(500);
    sampler.Sample();
    System.Threading.Thread.Sleep(500);
    var rows = sampler.Sample();
    var me = rows.FirstOrDefault(r => r.Pid == Environment.ProcessId);
    var kid = rows.FirstOrDefault(r => r.Pid == child.Id);
    bool sampleOk = me != null && me.MemBytes > 1_000_000 && me.Threads > 0 && me.Path.EndsWith(".exe") && me.Cpu >= 0 && me.Cpu <= 100
        && kid != null && kid.ParentPid == Environment.ProcessId && kid.Name.Equals("ping", StringComparison.OrdinalIgnoreCase) && !kid.Suspended;

    var wrongStart = kid.Started.AddSeconds(-10);
    bool pidReuseOk = !TaskActions.Suspend(child.Id, wrongStart).Ok
        && !TaskActions.Resume(child.Id, wrongStart).Ok
        && !TaskActions.SetPriority(child.Id, System.Diagnostics.ProcessPriorityClass.BelowNormal, wrongStart).Ok
        && !TaskActions.End(child.Id, false, wrongStart).Ok
        && !child.HasExited;
    bool suspendOk = TaskActions.Suspend(child.Id, kid.Started).Ok;
    System.Threading.Thread.Sleep(200);
    suspendOk &= sampler.Sample().Any(r => r.Pid == child.Id && r.Suspended);
    suspendOk &= TaskActions.Resume(child.Id, kid.Started).Ok;
    System.Threading.Thread.Sleep(200);
    suspendOk &= sampler.Sample().Any(r => r.Pid == child.Id && !r.Suspended);
    bool prioOk = TaskActions.SetPriority(child.Id, System.Diagnostics.ProcessPriorityClass.BelowNormal, kid.Started).Ok;
    bool endOk = TaskActions.End(child.Id, false, kid.Started).Ok && child.WaitForExit(3000);
    bool guardOk = TaskActions.IsProtected(4, "System") && TaskActions.IsProtected(999999, "lsass") && !TaskActions.End(Environment.ProcessId, false).Ok;

    bool blobOk = StartupList.IsEnabledBlob(null) && StartupList.IsEnabledBlob(new byte[] { 2 }) && !StartupList.IsEnabledBlob(new byte[] { 3 }) && StartupList.IsEnabledBlob(new byte[] { 6 });
    var startup = StartupList.List();
    var services = ServiceList.List();
    bool svcOk = services.Any(s => s.Name == "RpcSs" && s.State == "Running" && s.Pid > 0) && !ServiceList.Control("zaxlet-tidak-ada", "stop").Ok;

    bool ok = treeOk && sampleOk && pidReuseOk && suspendOk && prioOk && endOk && guardOk && blobOk && svcOk;
    Console.WriteLine(ok ? $"TASKMGR OK processes={rows.Count} startup={startup.Count} services={services.Count}"
        : $"TASKMGR GAGAL tree={treeOk} sample={sampleOk} pidReuse={pidReuseOk} suspend={suspendOk} prio={prioOk} end={endOk} guard={guardOk} blob={blobOk} svc={svcOk}");
    if (!ok) fail++;
}

// Self-check task manager data: our own sockets and child process must show up; machine specs must be plausible
{
    var v4 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); v4.Start();
    var v6 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.IPv6Loopback, 0); v6.Start();
    using var udp = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
    int p4 = ((System.Net.IPEndPoint)v4.LocalEndpoint).Port, p6 = ((System.Net.IPEndPoint)v6.LocalEndpoint).Port, pu = ((System.Net.IPEndPoint)udp.Client.LocalEndPoint).Port;
    var conns = NetTable.List();
    bool Has(string proto, int port, string state) => conns.Any(c => c.Proto == proto && c.LocalPort == port && c.State == state && c.Pid == Environment.ProcessId);
    bool netOk = Has("TCP", p4, "LISTEN") && Has("TCP6", p6, "LISTEN") && Has("UDP", pu, "");
    v4.Stop(); v6.Stop();

    using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 10 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
    System.Threading.Thread.Sleep(300);
    var d = ProcDetail.Get(child.Id, System.IO.Path.Combine(Environment.SystemDirectory, "ping.exe"));
    bool detailOk = d.CommandLine.Contains("-n 10 127.0.0.1") && d.User.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && d.Version.Length > 0 && d.Priority.Length > 0 && d.Elevated != null;
    try { child.Kill(); } catch (InvalidOperationException) { }

    var m = SysInfo.Machine();
    using var si = new SysInfo();
    si.Live(); System.Threading.Thread.Sleep(600);
    var live = si.Live();
    bool specOk = m.Cpu.Length > 0 && m.Cores > 0 && m.Logical == Environment.ProcessorCount && m.RamBytes > 1L << 30 && m.Gpus.Count > 0
        && m.Disks.Any(x => x.Bytes > 0 && x.Letters.Contains("C:")) && m.Os.Length > 0;
    bool liveOk = live.Processes > 30 && live.Threads > live.Processes && live.Handles > 1000 && live.CommittedBytes > 0 && live.CommitLimitBytes >= live.CommittedBytes
        && live.CachedBytes > 0 && live.PagedPoolBytes > 0 && live.CpuGHz > 0.2 && live.CpuGHz < 8 && live.DiskActivePct is >= 0 and <= 100;

    bool ok = netOk && detailOk && specOk && liveOk && ProcDetail.WindowedPids() != null;
    Console.WriteLine(ok ? "TASKDATA OK" : $"TASKDATA GAGAL net={netOk} detail={detailOk} spec={specOk} live={liveOk}");
    Console.WriteLine($"  cpu={m.Cpu} {m.Cores}/{m.Logical} {m.BaseGHz:0.00}GHz now={live.CpuGHz:0.00} ram={m.RamBytes >> 20}MB gpu={string.Join("|", m.Gpus)} disk={string.Join("|", m.Disks.Select(x => $"{x.Model} {x.Bytes / 1000000000}GB {x.Kind} {x.Letters}"))} nic={m.Nics.Count} win={ProcDetail.WindowedPids().Count} conn={conns.Count}");
    if (!ok) fail++;
}

// Self-check MonitorBrightness pure mapping and display name cleaning
{
    bool pctOk = MonitorBrightness.ToPercent(0, 0, 100) == 0
        && MonitorBrightness.ToPercent(50, 0, 100) == 50
        && MonitorBrightness.ToPercent(100, 0, 100) == 100
        && MonitorBrightness.ToPercent(20, 20, 80) == 0
        && MonitorBrightness.ToPercent(50, 20, 80) == 50
        && MonitorBrightness.ToPercent(80, 20, 80) == 100
        && MonitorBrightness.ToPercent(10, 20, 80) == 0
        && MonitorBrightness.ToPercent(99, 20, 80) == 100
        && MonitorBrightness.ToPercent(5, 10, 10) == 0;
    bool fromOk = MonitorBrightness.FromPercent(0, 20, 80) == 20
        && MonitorBrightness.FromPercent(50, 20, 80) == 50
        && MonitorBrightness.FromPercent(100, 20, 80) == 80
        && MonitorBrightness.FromPercent(-5, 20, 80) == 20
        && MonitorBrightness.FromPercent(120, 20, 80) == 80
        && MonitorBrightness.FromPercent(50, 10, 10) == 10;
    bool nameOk = MonitorBrightness.CleanDisplayName("Generic PnP Monitor") == null
        && MonitorBrightness.CleanDisplayName("  ") == null
        && MonitorBrightness.CleanDisplayName(null) == null
        && MonitorBrightness.CleanDisplayName(" DELL U2720Q ") == "DELL U2720Q";
    var noCon = new MonitorBrightness.Entry("ddc:x", "", false, "x", 0, 50, 0, 100);
    bool conOk = noCon.Contrast == -1 && !MonitorBrightness.SetContrast(noCon, 50, out _);
    bool ok = pctOk && fromOk && nameOk && conOk;
    Console.WriteLine(ok ? "BRIGHTNESS OK" : $"BRIGHTNESS GAGAL pct={pctOk} from={fromOk} name={nameOk} con={conOk}");
    if (!ok) fail++;
}


// Self-check Windows toast notification mirror pure logic
{
    var fmt1 = NotifMirror.FormatAlert("WhatsApp", new[] { "Budi", "Halo apa kabar\nBaris ketiga", "Baris keempat" });
    var fmt2 = NotifMirror.FormatAlert("Slack", new[] { "", "  Pesan satu  " });
    var fmtSelf = NotifMirror.FormatAlert("ZaxLet", new[] { "Peringatan", "Isi" });
    var fmtSelfCase = NotifMirror.FormatAlert(" zaxlet ", new[] { "Tes" });
    var fmtEmpty = NotifMirror.FormatAlert("App", new[] { "", "   \n  " });
    bool fmtOk = fmt1 == "WhatsApp: Budi · Halo apa kabar"
        && fmt2 == "Slack: Pesan satu"
        && fmtSelf == null && fmtSelfCase == null && fmtEmpty == null;

    var seen = new System.Collections.Generic.HashSet<uint>();
    var order = new System.Collections.Generic.Queue<uint>();
    bool init = false;
    var first = NotifMirror.SelectNew(new uint[] { 10, 20 }, x => x, seen, order, ref init, maxRemembered: 3);
    var second = NotifMirror.SelectNew(new uint[] { 10, 20, 30 }, x => x, seen, order, ref init, maxRemembered: 3);
    var third = NotifMirror.SelectNew(new uint[] { 30 }, x => x, seen, order, ref init, maxRemembered: 3);
    var fourth = NotifMirror.SelectNew(new uint[] { 20, 30 }, x => x, seen, order, ref init, maxRemembered: 3);
    var fifth = NotifMirror.SelectNew(new uint[] { 40, 50 }, x => x, seen, order, ref init, maxRemembered: 3);
    var sixth = NotifMirror.SelectNew(new uint[] { 10 }, x => x, seen, order, ref init, maxRemembered: 3);
    bool notifIdOk = init && first.Count == 0
        && second.SequenceEqual(new uint[] { 30 })
        && third.Count == 0
        && fourth.Count == 0
        && fifth.SequenceEqual(new uint[] { 40, 50 })
        && seen.Count == 3
        && sixth.SequenceEqual(new uint[] { 10 });

    bool delayOk = NotifMirror.NextDelayMs(0) == 1500
        && NotifMirror.NextDelayMs(2) == 1500
        && NotifMirror.NextDelayMs(3) == 3000
        && NotifMirror.NextDelayMs(4) == 6000
        && NotifMirror.NextDelayMs(10) == 30000;

    // a burst is shown one at a time (a wait after every message), at most three, the rest counted on the last
    System.Collections.Generic.List<string> Turns(params string[] msgs)
    {
        var seq = new System.Collections.Generic.List<string>();
        NotifMirror.ShowInTurn(msgs, seq.Add, () => { seq.Add("wait"); return System.Threading.Tasks.Task.CompletedTask; }).GetAwaiter().GetResult();
        return seq;
    }
    bool turnOk = Turns("a", "b").SequenceEqual(new[] { "a", "wait", "b", "wait" })
        && Turns("a", "b", "c", "d", "e").SequenceEqual(new[] { "a", "wait", "b", "wait", "c · +2 lagi", "wait" })
        && Turns().Count == 0;

    // a lasting failure (access revoked) is logged once, not on every poll
    bool logOk = NotifMirror.ShouldLog(1) && !NotifMirror.ShouldLog(2) && !NotifMirror.ShouldLog(100);

    bool ok = fmtOk && notifIdOk && delayOk && turnOk && logOk;
    Console.WriteLine(ok ? "NOTIFMIRROR OK" : $"NOTIFMIRROR GAGAL fmt={fmtOk} id={notifIdOk} delay={delayOk} turn={turnOk} log={logOk}");
    if (!ok) fail++;
}

// Self-check AudioViz: 1 kHz sine peaks in middle band; zero frame returns all 0; smoothing rises fast and falls slower
{
    var zero = AudioViz.BandLevels(new float[1024], 48000);
    bool zeroOk = zero.Length == AudioViz.Bands && zero.All(v => v == 0f);

    var sine1k = new float[1024];
    for (int i = 0; i < sine1k.Length; i++) sine1k[i] = (float)Math.Sin(2 * Math.PI * 1000 * i / 48000);
    var bands = AudioViz.BandLevels(sine1k, 48000);
    int midIdx = 3; // 750-1600 Hz
    bool peakOk = bands.Length == AudioViz.Bands && bands[midIdx] > 0.5f && bands.Where((_, i) => i != midIdx).All(v => bands[midIdx] > v);

    var sm = new float[AudioViz.Bands];
    AudioViz.Smooth(sm, bands);
    float afterRise = sm[midIdx];
    AudioViz.Smooth(sm, zero);
    float afterFall = sm[midIdx];
    bool smoothOk = afterRise > 0.4f && afterFall > 0.2f && afterFall < afterRise;

    bool vizOk = zeroOk && peakOk && smoothOk;
    Console.WriteLine(vizOk ? "AUDIOVIZ OK" : $"AUDIOVIZ GAGAL zero={zeroOk} peak={peakOk} smooth={smoothOk}");
    if (!vizOk) fail++;
}

// Self-check background mask cleanup: weak values cleared, near-solid made solid, detached specks under 5% of the subject dropped
{
    var mask = new float[100 * 100];
    void Block(int x0, int y0, int size, float v) { for (int y = y0; y < y0 + size; y++) for (int x = x0; x < x0 + size; x++) mask[y * 100 + x] = v; }
    Block(0, 0, 40, 0.95f);    // subject, 1600 px
    Block(60, 0, 10, 0.95f);   // separate object of 100 px (6%): kept
    Block(60, 60, 5, 0.95f);   // speck of 25 px: dropped
    Block(0, 60, 10, 0.1f);    // faint haze: cleared
    Block(20, 20, 1, 0.5f);    // mid value inside the subject: stays in between
    BgRemove.RefineMask(mask, 100, 100);
    bool maskOk = mask[0] == 1f && mask[60] == 1f && mask[60 * 100 + 60] == 0f && mask[60 * 100] == 0f && Math.Abs(mask[20 * 100 + 20] - 0.5f) < 0.001f;
    Console.WriteLine(maskOk ? "REFINEMASK OK" : "REFINEMASK GAGAL");
    if (!maskOk) fail++;
}

// Self-check notification presets: Quiet also turns off the pill visualizer
{
    var ps = new Settings { PillAudioViz = true };
    Presets.Apply(ps, "tenang");
    bool quietOk = !ps.PillAudioViz && Presets.Detect(ps) == "tenang";
    Presets.Apply(ps, "seimbang");
    bool balancedOk = ps.PillAudioViz && Presets.Detect(ps) == "seimbang";
    ps.PillAudioViz = false;
    bool customOk = Presets.Detect(ps) == "custom";
    bool presetOk = quietOk && balancedOk && customOk;
    Console.WriteLine(presetOk ? "PRESETS OK" : $"PRESETS GAGAL quiet={quietOk} balanced={balancedOk} custom={customOk}");
    if (!presetOk) fail++;
}

fail += DevTests.Run();   // checks of optional parts, compiled only when present

return fail;

static partial class DevTests
{
    public static int Run() { int fail = 0; Extra(ref fail); return fail; }
    static partial void Extra(ref int fail);
}
