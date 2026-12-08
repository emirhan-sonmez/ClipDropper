using System.Globalization;

namespace ClipDropper.App.UI;

internal static class Strings
{
    private static bool Tr => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

    private static string T(string english, string turkish) => Tr ? turkish : english;

    public static string AppName => "ClipDropper";
    public static string StatusStarting => T("Starting…", "Başlatılıyor…");
    public static string StatusWaiting => T("Waiting for your iPhone", "iPhone bekleniyor");
    public static string StatusNoDevices => T("No iPhone paired yet", "Henüz eşlenmiş iPhone yok");
    public static string StatusBluetoothOff => T("Bluetooth is off", "Bluetooth kapalı");
    public static string StatusBluetoothUnsupported => T("Bluetooth peripheral mode not supported", "Bluetooth çevre birimi modu desteklenmiyor");
    public static string StatusBluetoothFailed => T("Bluetooth unavailable", "Bluetooth kullanılamıyor");
    public static string StatusConnected(string name) => T($"Connected to {name}", $"{name} bağlı");
    public static string StatusTransferring => T("Transferring…", "Aktarılıyor…");
    public static string PairNewIphone => T("Pair new iPhone…", "Yeni iPhone eşle…");
    public static string SendFiles => T("Send files…", "Dosya gönder…");
    public static string OpenReceived => T("Open received files", "Gelen dosyaları aç");
    public static string SyncClipboard => T("Sync clipboard", "Panoyu eşitle");
    public static string ShowDropZone => T("Show drop zone", "Bırakma alanını göster");
    public static string Settings => T("Settings", "Ayarlar");
    public static string StartWithWindows => T("Start with Windows", "Windows ile başlat");
    public static string ExplorerMenu => T("“Send to iPhone” in Explorer", "Gezginde “iPhone'a gönder”");
    public static string Notifications => T("Notifications", "Bildirimler");
    public static string ChangeFolder => T("Change download folder…", "İndirme klasörünü değiştir…");
    public static string ManageDevices => T("Paired devices…", "Eşlenmiş cihazlar…");
    public static string OpenLogs => T("Open log folder", "Günlük klasörünü aç");
    public static string Recent => T("Recent", "Son aktarımlar");
    public static string NothingYet => T("Nothing yet", "Henüz bir şey yok");
    public static string Quit => T("Quit ClipDropper", "ClipDropper'dan çık");
    public static string SendToIphone => T("Send to iPhone", "iPhone'a gönder");
    public static string Open => T("Open", "Aç");
    public static string ShowInFolder => T("Show in folder", "Klasörde göster");
    public static string TextReceived => T("Text copied from iPhone", "iPhone'dan metin kopyalandı");
    public static string ImageReceived => T("Image copied from iPhone", "iPhone'dan görsel kopyalandı");
    public static string FileReceived => T("File received", "Dosya alındı");
    public static string Sending(string name) => T($"Sending {name}", $"{name} gönderiliyor");
    public static string QueuedUntilConnected(string name) => T($"{name} will be sent when your iPhone connects", $"{name}, iPhone bağlandığında gönderilecek");
    public static string Delivered(string name) => T($"{name} delivered", $"{name} teslim edildi");
    public static string SendFailed(string name) => T($"Could not send {name}", $"{name} gönderilemedi");
    public static string PairTitle => T("Pair your iPhone", "iPhone'unu eşle");
    public static string PairSubtitle => T("Open ClipDropper on your iPhone, tap Pair and scan this code.", "iPhone'da ClipDropper'ı aç, Eşle'ye dokun ve bu kodu tara.");
    public static string PairExpiresIn(int seconds) => T($"Code expires in {seconds} s", $"Kodun süresi {seconds} sn içinde doluyor");
    public static string PairExpired => T("This code has expired.", "Bu kodun süresi doldu.");
    public static string PairLocked => T("Too many wrong attempts. Make a new code.", "Çok fazla hatalı deneme. Yeni kod oluştur.");
    public static string PairSucceeded(string name) => T($"Paired with {name}", $"{name} ile eşlendi");
    public static string NewCode => T("New code", "Yeni kod");
    public static string Cancel => T("Cancel", "İptal");
    public static string Close => T("Close", "Kapat");
    public static string Done => T("Done", "Tamam");
    public static string DevicesTitle => T("Paired devices", "Eşlenmiş cihazlar");
    public static string DevicesEmpty => T("No devices yet. Pair your iPhone to get started.", "Henüz cihaz yok. Başlamak için iPhone'unu eşle.");
    public static string Rename => T("Rename", "Yeniden adlandır");
    public static string Remove => T("Remove", "Kaldır");
    public static string RemoveConfirm(string name) => T($"Remove {name}? It will need to pair again.", $"{name} kaldırılsın mı? Tekrar eşlenmesi gerekecek.");
    public static string PairedOn(DateTimeOffset date) => T($"Paired {date.LocalDateTime:d MMM yyyy}", $"Eşlenme: {date.LocalDateTime:d MMM yyyy}");
    public static string ConnectedNow => T("Connected", "Bağlı");
    public static string RenameTitle => T("Rename device", "Cihazı yeniden adlandır");
    public static string Save => T("Save", "Kaydet");
    public static string DropHere => T("Drop files to send", "Göndermek için dosyaları bırak");
    public static string DropHint => T("They go straight to your iPhone", "Doğrudan iPhone'una gider");
    public static string ChooseFolderDescription => T("Choose where received files are saved", "Gelen dosyaların kaydedileceği yeri seç");
    public static string Clipboard => T("Clipboard", "Pano");
}
