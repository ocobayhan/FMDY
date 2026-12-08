using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace DynamicAbility
{
    /// <summary>
    /// Yükleyicinin (src/DynamicAbility.Loader) çağırdığı giriş noktası. Bu derleme BepInEx eklentisi değil:
    /// <c>DynamicAbility.Logic.bin</c> olarak kurulur, yükleyici onu bellekten yükler ve dosya değişince oyun açıkken
    /// yeniden yükler. Yeniden yüklemede eski sürümün paneli kapatılır; durum zaten diskte (durum-/panel-*.json).
    /// </summary>
    public static class Entry
    {
        private static Controller _controller;

        public static void Start(ConfigFile config, ManualLogSource log, Il2CppSystem.Object owner, bool reload)
        {
            Plugin.Init(config, log);
            // Yönetim uygulaması (Haziran 2027): eklenti kapalıyken de denetleyici çalışır (yalnızca canlı durum + komutlar), böylece
            // uygulamadan açılıp kapatılabilir.
            _controller = new Controller(owner);
            if (!Plugin.Enabled.Value) Plugin.L.LogInfo("Dynamic Ability ayarlarda kapalı (yönetim uygulamasından açılabilir).");
            Plugin.L.LogInfo($"Dynamic Ability {Plugin.Version} {(reload ? "yeniden " : "")}yüklendi (yazma modu: {Plugin.WriteMode.Value}; çıktı: {Plugin.OutputFolder()})");
            if (reload) _controller.NotifyReloaded();
        }

        public static void Update() => _controller?.Update();

        public static bool CanUnload() => _controller == null || _controller.CanUnload;

        public static void Shutdown()
        {
            try { _controller?.Shutdown(); }
            finally { _controller = null; }
        }
    }

    internal static class Plugin
    {
        public const string Version = "0.2.0";

        internal static ManualLogSource L;
        internal static ConfigFile Cfg; // yönetim uygulamasının "ayarlar" komutu için (Reload)
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> HotkeyText;
        internal static ConfigEntry<int> MinDaysBetweenUpdates;
        internal static ConfigEntry<bool> Diagnostics;
        internal static ConfigEntry<string> WriteMode;
        internal static ConfigEntry<string> WriteCareers;
        internal static ConfigEntry<string> ActiveCareers;
        internal static ConfigEntry<string> PanelHotkey;
        internal static ConfigEntry<bool> AutoUpdate;
        internal static ConfigEntry<int> AutoIntervalDays;
        internal static ConfigEntry<bool> ShowToast;
        internal static ConfigEntry<string> WriteTestHotkey;
        internal static ConfigEntry<int> WriteTestAmount;
        internal static ConfigEntry<string> DiscoveryHotkey;
        internal static ConfigEntry<int> LeagueCount;
        internal static ConfigEntry<string> LeagueContinent;
        internal static ConfigEntry<bool> HolidaySnapshots;
        internal static ConfigEntry<bool> LockDuringUpdate;
        internal static ConfigEntry<int> UpdateDayOfMonth;
        internal static ConfigEntry<bool> ChunkedUpdate;
        internal static ConfigEntry<bool> InGameDisplay;
        internal static ConfigEntry<string> Impact;

        /// <summary>Config girdileri; yeniden yüklemede aynı anahtarlar mevcut girdiyi döndürür (değerler korunur).</summary>
        internal static void Init(ConfigFile Config, ManualLogSource log)
        {
            L = log;
            Output.Warn = m => log.LogWarning(m);
            Cfg = Config;
            Enabled = Config.Bind("General", "Enabled", true, "Modu aç/kapat.");
            HotkeyText = Config.Bind("General", "Hotkey", "Ctrl+F6",
                "Elle güncelleme (uygulamadaki 'Refresh lists now' ile aynı): oyun boştayken ligleri okur, vadesi gelmişse günceller. Biçim: [Ctrl+][Shift+][Alt+]<F1-F24, A-Z, 0-9>.");
            MinDaysBetweenUpdates = Config.Bind("General", "MinDaysBetweenUpdates", 14,
                "Son güncellemeden bu kadar oyun günü geçmeden basılırsa yalnızca önizleme yazılır, durum ilerletilmez.");
            // Yayın varsayılanı (denetim 05.12.2026): "Test" yeni kullanıcıda hiçbir şeyi değiştirmiyor, uygulama yine "All good" diyordu.
            // Yazma zaten yalnızca "Bu kariyerde başlat" (onaylı) denmiş kariyerlerde; mevcut cfg dosyalarındaki değer korunur.
            WriteMode = Config.Bind("General", "WriteMode", "Secili",
                "Oyuna yazma: 'Kuru' = hiç yazma, yalnızca öneri dosyaları; 'Test' = yalnızca kayıt adında 'test' geçen kariyerlere yaz; "
                + "'Secili' / 'Acik' = başlatılan (ActiveCareers) bütün kariyerlere yaz (asıl kariyer için). Başlatılmamış kariyerde hiçbir modda bir şey yapılmaz.");
            // Kullanıcı (01.12.2026, asıl kariyere geçiş hazırlığı): "Acik" bilgisayardaki bütün kayıtlara yazıyordu -> seçili kariyerler.
            // Kullanıcı (01.12.2026: "kariyer açınca direkt okumasın, başla tuşu olsun"): FMDY yalnızca başlatılan kariyerlerde çalışır.
            ActiveCareers = Config.Bind("General", "ActiveCareers", "",
                "FMDY'nin çalıştığı kariyerlerin dosya önekleri (kariyerler.txt'deki ikinci alan), virgülle. Listede olmayan kariyerde hiçbir okuma/yazma yapılmaz. Yönetim uygulamasındaki 'Bu kariyerde başlat' ekler.");
            WriteCareers = Config.Bind("General", "WriteCareers", "",
                "WriteMode = Secili iken yazılacak kariyerlerin dosya önekleri (kariyerler.txt'deki ikinci alan), virgülle. Yönetim uygulamasından seçilir.");
            AutoUpdate = Config.Bind("General", "AutoUpdate", true,
                "Oyun tarihini izleyip güncellemeyi kendiliğinden yap (lig sezonu sürerken, oyun boştayken). Kapalıysa yalnızca kısayolla.");
            AutoIntervalDays = Config.Bind("General", "AutoIntervalDays", 18,
                "Otomatik güncellemeler arası oyun günü (sezonda ~20 güncelleme için 18).");
            PanelHotkey = Config.Bind("General", "PanelHotkey", "Ctrl+F9",
                "Oyun içi FMDY kutusunu açar/kapatır (durum, aç/kapat, elle güncelleme).");
            ShowToast = Config.Bind("General", "ShowToast", true,
                "Güncellemeden sonra ekranın sağ altında birkaç saniyelik bildirim göster.");
            LeagueCount = Config.Bind("Leagues", "LeagueCount", 10,
                "Artık kullanılmıyor (07.12.2026): ligler kariyer başına seçilir (Ctrl+F9 > Leagues ya da FMDY uygulaması; ligler-<önek>.txt).");
            LeagueContinent = Config.Bind("Leagues", "LeagueContinent", "Europe",
                "Liglerin seçildiği kıta (Europe/Avrupa/Europa… oyunun dili fark etmez). Boş bırakılırsa tüm dünyanın itibara göre ilk N ligi.");
            Diagnostics = Config.Bind("Developer", "Diagnostics", false,
                "Ham okuma dökümünü (ham-veri.txt) ve PersonReference/TeamReference özellik adlarını da yaz.");
            // Araştırma (01.12.2026): Ctrl+F6'nın yanında, varsayılan açık ve ikinci basışta bütün kadroya yazıyordu -> varsayılan kapalı.
            WriteTestHotkey = Config.Bind("Developer", "WriteTestHotkey", "",
                "Yazma testi (geliştirici): yalnızca adında 'test' geçen kayıtta, kadrondan bir oyuncunun CA'sını +1 yazar; sonraki basışlarda kalıcılığı raporlar. Boş = kapalı (önerilen).");
            DiscoveryHotkey = Config.Bind("Developer", "DiscoveryHotkey", "",
                "Boş = kapalı (önerilen). Çoklu lig keşfi: oyunun Dünya menüsünü ve turnuvaların özelliklerini kesif-*.txt dosyalarına yazar (oyuna yazmaz).");
            UpdateDayOfMonth = Config.Bind("General", "UpdateDayOfMonth", 10,
                "Form güncellemesi her ayın bu gününde (1-28). 0 = AutoIntervalDays aralığıyla (18 gün).");
            LockDuringUpdate = Config.Bind("General", "LockDuringUpdate", true,
                "Güncelleme sürerken ekranı kilitler (Devam/tatil düğmelerine tıklanamaz); ilerleme ve İptal düğmesi gösterilir. En fazla 6 dakika. "
                + "Parçalı güncelleme açıkken yalnızca elle güncellemede, milli turnuva ödülünde ve 10 günden fazla geciken dönemde kullanılır.");
            // Kullanıcı (04.12.2026: "2 ayda bir oyunu durdurma, oyun ilerlerse yapamama ... çok mini parçalara bölerek çözebilir miyiz"):
            // otomatik güncelleme ekranı kilitlemeden, oyun boştayken lig lig yapılır; Devam'a basılınca o an okunan lig bırakılır,
            // kalanlar sonraki duraklamada sürer.
            ChunkedUpdate = Config.Bind("General", "ChunkedUpdate", true,
                "Parçalı güncelleme: otomatik güncelleme oyunu kilitlemeden, oyun boştayken lig lig yapılır. Devam'a basılırsa yarım kalan lig "
                + "bırakılır, kalanlar oyun bir sonraki durduğunda sürer. Dönem 10 günden fazla gecikirse kilitli (tek seferde) güncelleme yapılır.");
            // Kullanıcı (04.12.2026): "oyunda özgün tema kullananlar için oyun dışı kullanma seçeneği; oyun içindeki görselleştirmeleri
            // kaldırırız" -> kapalıyken portaldaki FMDY sekmesi ve oyuncu profilindeki bölüm eklenmez (FMDY uygulaması kullanılır).
            InGameDisplay = Config.Bind("General", "InGameDisplay", true,
                "Oyun içi görünüm: portalda FMDY sekmesi ve oyuncu profilinde sezon formu. Özel arayüz teması (skin) kullananlar kapatıp FMDY uygulamasını kullanabilir.");
            // Kullanıcı (08.12.2026): "ayar seçeneği ekleyelim, şimdiki ayarı uzun süre test ettik, kullanıcı hangisini istediğini seçsin".
            Impact = Config.Bind("General", "Impact", "Standart",
                "Form etkisinin gücü: 'Standart' (uzun süre test edilen) ya da 'Guclu' (iyi/kötü sezonlar daha fazla iz bırakır; lig ve yaş "
                + "ortalamaları aynı kalır). Sonraki güncellemeden itibaren geçerli.");
            HolidaySnapshots = Config.Bind("General", "HolidaySnapshots", true,
                "Tatilde arka planda yalnızca okuma: her lig için 18 günde bir oyuncu istatistiklerinin fotoğrafı (tatil-*.json). Dönüşte fotoğraflar sırayla işlenir ve oyuna o zaman yazılır.");
            WriteTestAmount = Config.Bind("Developer", "WriteTestAmount", 10,
                "Yazma testinin nitelik aşamasında oyuncunun ilk CA'sına göre toplam CA artışı (nitelikler buna göre dağıtılır, gerekirse PA = CA+5). Ekranda görünsün diye büyük.");
        }

        internal static string OutputFolder() => Path.Combine(Paths.BepInExRootPath, "DynamicAbility");
    }
}
