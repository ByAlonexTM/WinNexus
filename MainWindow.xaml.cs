using Microsoft.Win32;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WinNexus;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ObservableCollection<ProcessRow> _processes = [];
    private readonly ObservableCollection<StartupRow> _startup = [];
    private readonly CpuSampler _cpu = new();
    private List<string> _cleanupFiles = [];
    private long _cleanupBytes;
    private long? _baselineScore;
    private static string PowerPlanBackupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinNexus", "power-plan-backup.txt");

    public MainWindow()
    {
        InitializeComponent();
        ProcessGrid.ItemsSource = _processes;
        StartupGrid.ItemsSource = _startup;
        OsLabel.Text = OperatingSystem.IsWindows()
            ? $"{Environment.OSVersion.Version}  ·  {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}"
            : "Windows hedefli uygulama";
        if (!OperatingSystem.IsWindows())
        {
            StatusDot.Fill = System.Windows.Media.Brushes.Orange;
            FooterText.Text = "Windows'a özgü özellikler bu işletim sisteminde çalıştırılamaz.";
        }
        _timer.Tick += (_, _) => RefreshMetrics();
        _timer.Start();
        RefreshMetrics();
        RefreshProcesses();
    }

    private void RefreshMetrics()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var cpu = _cpu.ReadPercent();
            var memory = NativeMemory.GetStatus();
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            CpuValue.Text = $"{cpu:F0}%";
            CpuBar.Value = cpu;
            RamValue.Text = $"{memory.UsedPercent:F0}%  ·  {memory.UsedGb:F1}/{memory.TotalGb:F1} GB";
            RamBar.Value = memory.UsedPercent;
            var diskPercent = 100d * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
            DiskValue.Text = $"{Bytes(drive.AvailableFreeSpace)} boş";
            DiskBar.Value = diskPercent;
            AnalysisText.Text = $"{Environment.ProcessorCount} mantıksal işlemci · Windows {Environment.OSVersion.Version} · " +
                                (memory.UsedPercent >= 85 ? "Bellek kullanımı yüksek. En çok bellek kullanan işlemleri inceleyin." : "Bellek kullanımı normal aralıkta.") +
                                $" {drive.Name} sürücüsü %{diskPercent:F0} dolu.";
            FooterText.Text = $"Aktualisiert {DateTime.Now:HH:mm:ss}  ·  Messwerte lokal ermittelt";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            FooterText.Text = $"Messfehler: {ex.Message}";
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshMetrics();

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows()) return;
        var m = NativeMemory.GetStatus();
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var suggestion = m.UsedPercent > 85
            ? "Bellek baskısı yüksek: İşlemler sekmesinde gereksiz uygulamaları kontrol edin. Windows servislerini kapatmanız önerilmez."
            : drive.AvailableFreeSpace < 20L * 1024 * 1024 * 1024
                ? "Disk alanı düşük: Temizlik sekmesinde kullanıcı geçici dosyalarını inceleyin."
                : Environment.ProcessorCount >= 8
                    ? "Çok çekirdekli sistem: Varsayılan Windows güç yönetimini koruyun; oyun performansını gerçek oyun içi ölçümlerle kıyaslayın."
                    : "Dengeli profil: Güvenli değişiklik gerekmiyor. Sistem ayarları değiştirilmedi.";
        AnalysisText.Text = suggestion;
    }

    private async void Benchmark_Click(object sender, RoutedEventArgs e)
    {
        BenchmarkResult.Text = "Ölçülüyor…";
        try
        {
            var result = await Task.Run(RunBenchmark);
            if (_baselineScore is null)
            {
                _baselineScore = result.Score;
                BenchmarkResult.Text = $"Başlangıç skoru: {result.Score:N0} · {result.Elapsed.TotalSeconds:F2} sn · {result.MemoryMb} MB kopyalandı";
            }
            else
            {
                var change = 100d * (result.Score - _baselineScore.Value) / _baselineScore.Value;
                BenchmarkResult.Text = $"Önce: {_baselineScore.Value:N0} → Sonra: {result.Score:N0} ({change:+0.0;-0.0;0.0}%) · {result.Elapsed.TotalSeconds:F2} sn";
            }
        }
        catch (Exception ex) { BenchmarkResult.Text = $"Benchmark başarısız: {ex.Message}"; }
    }

    private static BenchmarkRow RunBenchmark()
    {
        var timer = Stopwatch.StartNew();
        const int count = 8_000_000;
        double sum = 0;
        for (var i = 1; i <= count; i++) sum += Math.Sqrt(i) * Math.Sin(i);
        var source = new byte[16 * 1024 * 1024];
        var target = new byte[source.Length];
        Random.Shared.NextBytes(source);
        for (var i = 0; i < 4; i++) Buffer.BlockCopy(source, 0, target, 0, source.Length);
        GC.KeepAlive(sum + target[^1]);
        timer.Stop();
        return new BenchmarkRow(Math.Max(1, (long)(count * 1000d / Math.Max(1, timer.ElapsedMilliseconds))), timer.Elapsed, source.Length / 1024 / 1024);
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e) => RefreshProcesses();

    private void RefreshProcesses()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rows = Process.GetProcesses()
            .Select(p =>
            {
                try { return new ProcessRow(p.Id, p.ProcessName, p.WorkingSet64 / (1024d * 1024d), p.Responding); }
                catch { return null; }
                finally { p.Dispose(); }
            })
            .Where(p => p is not null)
            .OrderByDescending(p => p!.MemoryMb)
            .Take(250)
            .ToArray();
        _processes.Clear();
        foreach (var row in rows) _processes.Add(row!);
    }

    private Process? SelectedProcess()
    {
        if (ProcessGrid.SelectedItem is not ProcessRow row) return null;
        try { return Process.GetProcessById(row.Id); }
        catch (ArgumentException) { return null; }
    }

    private void KillProcess_Click(object sender, RoutedEventArgs e)
    {
        using var process = SelectedProcess();
        if (process is null) { MessageBox.Show("Önce çalışan bir işlem seçin."); return; }
        if (process.Id == Environment.ProcessId) { MessageBox.Show("WinNexus işlemi kapatılamaz."); return; }
        if (MessageBox.Show($"“{process.ProcessName}” (PID {process.Id}) işlemi sonlandırılsın mı? Kaydedilmemiş veriler kaybolabilir.",
                "İşlemi kapat", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { process.Kill(); FooterText.Text = "İşlem sonlandırıldı."; RefreshProcesses(); }
        catch (Exception ex) { MessageBox.Show($"İşlem kapatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Priority_Click(object sender, RoutedEventArgs e)
    {
        using var process = SelectedProcess();
        if (process is null) { MessageBox.Show("Önce çalışan bir işlem seçin."); return; }
        var priority = PriorityBox.SelectedIndex switch
        {
            1 => ProcessPriorityClass.AboveNormal,
            2 => ProcessPriorityClass.BelowNormal,
            _ => ProcessPriorityClass.Normal
        };
        try
        {
            process.PriorityClass = priority;
            FooterText.Text = $"{process.ProcessName} önceliği {priority} olarak ayarlandı.";
        }
        catch (Exception ex) { MessageBox.Show($"Öncelik değiştirilemedi: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows()) return;
        _startup.Clear();
        ReadRunKeys(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Kullanıcı");
        ReadRunKeys(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "Bilgisayar");
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Kullanıcı klasörü");
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Ortak klasör");
    }

    private void ReadRunKeys(RegistryKey root, string path, string scope)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
                _startup.Add(new StartupRow(name, Convert.ToString(key.GetValue(name), CultureInfo.CurrentCulture) ?? "", scope));
        }
        catch (Exception ex) { FooterText.Text = $"Başlangıç kayıt defteri okunamadı: {ex.Message}"; }
    }

    private void ReadStartupFolder(string path, string scope)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path))
                _startup.Add(new StartupRow(Path.GetFileName(file), file, scope));
        }
        catch (Exception ex) { FooterText.Text = $"Başlangıç klasörü okunamadı: {ex.Message}"; }
    }

    private async void Services_Click(object sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var result = await RunProcess("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
                "Get-CimInstance Win32_Service | Select-Object -First 250 Name,DisplayName,State,StartMode | ConvertTo-Json -Compress"]);
            using var json = System.Text.Json.JsonDocument.Parse(result);
            var services = json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                ? json.RootElement.EnumerateArray().ToArray()
                : [json.RootElement];
            _startup.Clear();
            foreach (var service in services)
            {
                var name = JsonText(service, "Name");
                var description = $"{JsonText(service, "DisplayName")} · {JsonText(service, "State")} · {JsonText(service, "StartMode")}";
                _startup.Add(new StartupRow(name, description, "Salt okunur"));
            }
        }
        catch (Exception ex) { MessageBox.Show($"Servis listesi alınamadı: {ex.Message}"); }
    }

    private void ScanCleanup_Click(object sender, RoutedEventArgs e)
    {
        var path = Path.GetFullPath(Path.GetTempPath());
        _cleanupFiles = EnumerateTempFiles(path).ToList();
        _cleanupBytes = _cleanupFiles.Sum(file => { try { return new FileInfo(file).Length; } catch { return 0L; } });
        CleanupInfo.Text = $"Kapsam: {path} · Bulunan dosyalar: {Bytes(_cleanupBytes)}. Yalnızca bu kullanıcıya ait geçici klasör taranır.";
    }

    private void RunCleanup_Click(object sender, RoutedEventArgs e)
    {
        if (_cleanupBytes == 0) { MessageBox.Show("Önce alan hesabı yapın. Temizlenecek dosya bulunamadı."); return; }
        if (MessageBox.Show($"{Bytes(_cleanupBytes)} geçici dosya silinsin mi? Açık/kullanımdaki dosyalar atlanır; işlem geri alınamaz.",
                "Geçici dosyaları temizle", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        long deleted = 0;
        foreach (var file in _cleanupFiles)
        {
            try
            {
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                var size = new FileInfo(file).Length;
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                deleted += size;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SystemException) { }
        }
        _cleanupFiles.Clear();
        _cleanupBytes = 0;
        CleanupInfo.Text = $"Silinen dosyalar: {Bytes(deleted)}. Kullanımdaki/erişilemeyen dosyalar atlandı.";
    }

    private static IEnumerable<string> EnumerateTempFiles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var dir))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir).ToArray(); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (var file in files) yield return file;
            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(dir).ToArray(); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (var child in children)
            {
                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void Sfc_Click(object sender, RoutedEventArgs e) => StartWindowsRepair("sfc.exe", ["/scannow"], "SFC /scannow");
    private void Dism_Click(object sender, RoutedEventArgs e) => StartWindowsRepair("dism.exe", ["/Online", "/Cleanup-Image", "/ScanHealth"], "DISM sağlık taraması");

    private void StartWindowsRepair(string file, string[] args, string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (MessageBox.Show($"{name} yönetici izni isteyebilir ve uzun sürebilir. Komut yeni bir pencerede başlatılsın mı?",
                "Windows onarımı", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
        try
        {
            Process.Start(new ProcessStartInfo(file) { Arguments = string.Join(" ", args), UseShellExecute = true, Verb = "runas" });
            FooterText.Text = $"{name} başlatıldı; sonuç Windows komut penceresinde görüntülenir.";
        }
        catch (Exception ex) { MessageBox.Show($"Onarım aracı başlatılamadı: {ex.Message}"); }
    }

    private async void Network_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = await RunProcess("netsh.exe", ["interface", "tcp", "show", "global"]);
            NetworkInfo.Text = text.Length > 2500 ? text[..2500] : text;
        }
        catch (Exception ex) { NetworkInfo.Text = $"Ağ bilgisi alınamadı: {ex.Message}"; }
    }

    private async void WingetSearch_Click(object sender, RoutedEventArgs e)
    {
        var query = WingetQuery.Text.Trim();
        if (query.Length < 2) { WingetOutput.Text = "Arama için en az iki karakter girin."; return; }
        await WingetCommand(["search", query]);
    }

    private async void WingetList_Click(object sender, RoutedEventArgs e) => await WingetCommand(["list"]);

    private async void ApplyPowerPlan_Click(object sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (File.Exists(PowerPlanBackupPath))
        {
            MessageBox.Show("Önceki güç planı için yedek zaten var. Yeni ayar uygulanmadı; önce geri yükleyin.");
            return;
        }
        if (MessageBox.Show("Windows'un Yüksek Performans planı etkinleştirilecek. Güç tüketimi ve sıcaklık artabilir. Önceki plan yedeklenir ve bu ekrandan geri alınabilir. Devam edilsin mi?",
                "Güç planı", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var active = await RunProcess("powercfg.exe", ["/getactivescheme"]);
            var match = Regex.Match(active, @"\{([0-9a-fA-F-]{36})\}");
            if (!match.Success) throw new InvalidOperationException("Etkin güç planı GUID'si çözümlenemedi; ayar değiştirilmedi.");
            Directory.CreateDirectory(Path.GetDirectoryName(PowerPlanBackupPath)!);
            await File.WriteAllTextAsync(PowerPlanBackupPath, match.Groups[1].Value);
            try { await RunProcess("powercfg.exe", ["/setactive", "SCHEME_MIN"]); }
            catch
            {
                File.Delete(PowerPlanBackupPath);
                throw;
            }
            FooterText.Text = "Yüksek Performans güç planı etkin. Geri Alma sekmesinden önceki planı yükleyebilirsiniz.";
        }
        catch (Exception ex) { MessageBox.Show($"Güç planı değiştirilemedi: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void RestorePowerPlan_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(PowerPlanBackupPath)) { MessageBox.Show("Geri yüklenecek güç planı yedeği bulunamadı."); return; }
        try
        {
            var guid = (await File.ReadAllTextAsync(PowerPlanBackupPath)).Trim();
            if (!Regex.IsMatch(guid, @"^[0-9a-fA-F-]{36}$")) throw new InvalidDataException("Güç planı yedeği geçersiz.");
            await RunProcess("powercfg.exe", ["/setactive", guid]);
            File.Delete(PowerPlanBackupPath);
            FooterText.Text = "Önceki Windows güç planı geri yüklendi.";
        }
        catch (Exception ex) { MessageBox.Show($"Güç planı geri yüklenemedi: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async Task WingetCommand(string[] args)
    {
        try { WingetOutput.Text = await RunProcess("winget.exe", args); }
        catch (Exception ex) { WingetOutput.Text = $"Winget çalıştırılamadı: {ex.Message}\nWindows 10/11 App Installer (winget) kurulu ve PATH üzerinde olmalıdır."; }
    }

    private static async Task<string> RunProcess(string file, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{file} başlatılamadı.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"{file} 45 saniye içinde tamamlanmadı.");
        }
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0) throw new InvalidOperationException($"{file} kod {process.ExitCode}: {error.Trim()} {output.Trim()}".Trim());
        return string.IsNullOrWhiteSpace(error) ? output : $"{output}\n{error}";
    }

    private static string JsonText(System.Text.Json.JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.ToString() : "";

    private static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:F1} {units[unit]}";
    }

    private sealed record ProcessRow(int Id, string Name, double MemoryMb, bool NotResponding);
    private sealed record StartupRow(string Name, string Command, string Scope);
    private sealed record BenchmarkRow(long Score, TimeSpan Elapsed, int MemoryMb);

    private sealed class CpuSampler
    {
        private ulong _idle, _kernel, _user;
        private bool _initialized;

        public double ReadPercent()
        {
            if (!NativeMemory.GetSystemTimes(out var idle, out var kernel, out var user))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!_initialized) { _idle = idle; _kernel = kernel; _user = user; _initialized = true; return 0; }
            var idleDelta = idle - _idle;
            var totalDelta = (kernel - _kernel) + (user - _user);
            _idle = idle; _kernel = kernel; _user = user;
            return totalDelta == 0 ? 0 : Math.Clamp(100d * (totalDelta - idleDelta) / totalDelta, 0, 100);
        }
    }

    private static class NativeMemory
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MemoryStatus
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

        [DllImport("kernel32.dll", EntryPoint = "GetSystemTimes", SetLastError = true)]
        private static extern bool GetSystemTimesNative(out FileTime idle, out FileTime kernel, out FileTime user);

        [StructLayout(LayoutKind.Sequential)]
        private struct FileTime { public uint Low; public uint High; public readonly ulong Value => ((ulong)High << 32) | Low; }

        public static (double UsedPercent, double UsedGb, double TotalGb) GetStatus()
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (!GlobalMemoryStatusEx(ref status)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return (status.MemoryLoad, (status.TotalPhys - status.AvailPhys) / 1073741824d, status.TotalPhys / 1073741824d);
        }

        public static bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user)
        {
            var success = GetSystemTimesNative(out var i, out var k, out var u);
            idle = i.Value; kernel = k.Value; user = u.Value;
            return success;
        }
    }
}
