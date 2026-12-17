# OtoEkranKayıt

Fare hareket ettiği anda **otomatik ekran kaydı başlatan**, fare belli bir süre durunca **kaydı kendiliğinden bitiren**
Windows 10 / Windows 11 uygulaması. Sistem tepsisinde (saatin yanında) sessizce çalışır.

## Öğrenme modu (v1.1) — Claude'a iş öğretmek için

Video, Claude için "izlenebilir" değildir; bu yüzden uygulama videoyla birlikte çalışmayı **yazıya ve ekran görüntülerine** de döker:

- Her **tıklama** (nereye, hangi pencerede, mümkünse hangi düğme/kutu adına), her **yazılan metin**, her **pencere değişimi**
  zaman damgasıyla `adimlar.md` dosyasına yazılır; önemli anların **ekran görüntüsü** (`shots\`) alınır. Tıklanan yer kırmızı halkayla işaretlenir.
- **Görev adı:** yeni bir işe başlarken köşede küçük bir kutu çıkar (odağı çalmaz): "Hangi işi yapıyorsunuz?" (örn. *Fatura girişi*).
- **Not:** `Ctrl+Alt+N` ile bir adımın nedeni/kuralı yazılır (örn. *"5.000 TL üstü müdüre sorulur"*). En değerli veri budur.
- **Şifre alanlarına yazılanlar kaydedilmez.**
- Paketler **teslim klasörüne** (örn. Google Drive'da eşitlenen bir klasör) kopyalanır; bir **envanter** dosyası hangi gün hangi görevin kaç olayla kaydedildiğini gösterir.
- **Ekran okuma testi:** Mikro gibi bir programın düğme adlarının Windows tarafından okunup okunamadığını sınar (tepsi menüsü).
- Yeni sürüm çıkınca bilgisayar boştayken **kendiliğinden güncellenir**.

Adım dosyalarının biçimi için bkz. [KULLANIM-MUHASEBECI.md](KULLANIM-MUHASEBECI.md).

## Özellikler

- Fare hareket edince kayıt otomatik başlar, ayarlanan süre (varsayılan 60 sn) hareketsiz kalınca otomatik biter
- **Çalışma saatleri**: Ayarlar → Genel'den gün ve saat aralığı seçilirse kayıt (video ve adım kaydı) yalnızca o aralıkta alınır; saat dolunca süren kayıt kendiliğinden biter. Gece yarısını aşan aralıklar (örn. 22:00–06:00) desteklenir. Ana şalter her zaman önceliklidir
- Kaydı tek hamleyle tamamen kapatıp açabilirsiniz (tepsi menüsü, ayar penceresinin üstündeki düğme veya `Ctrl+Alt+P`): video ve adım kaydı birlikte durur; elle kayıt da alınabilir (`Ctrl+Alt+R`)
- Ayarlar penceresi: bekleme süresi, hareket hassasiyeti, tıklama/klavye etkinliği, monitör seçimi, FPS, kalite, çözünürlük,
  imleç, video kodlayıcı, mikrofon, dosya bölme, kayıt klasörü, eski kayıtları otomatik silme, disk sınırı
- NVIDIA / Intel / AMD ekran kartı kodlayıcılarını otomatik algılar (işlemciyi yormaz); yoksa yazılım kodlayıcıya döner
- Çıktı: standart **MP4** (H.264). Elektrik kesilse bile o ana kadarki kayıt kurtarılır
- Oturum kilitlenince veya bilgisayar uykuya geçince kayıt durur
- Windows ile birlikte otomatik başlar (kapatılabilir)
- Kurulum için yönetici yetkisi gerekmez; .NET veya başka bir program kurmanız gerekmez

## Kurulum

1. Bu sayfanın sağındaki **Releases** bölümüne girin (veya doğrudan:
   `https://github.com/xfranerx53/oto-ekran-kayit/releases/latest`).
   Depo **özel (private)** ise önce GitHub hesabınızla giriş yapmış olmalısınız.
2. **Assets** altındaki **`OtoEkranKayit-Setup.exe`** dosyasını indirin.
3. İndirdiğiniz dosyaya çift tıklayın.
4. **Windows "Bilgisayarınızı korudu" (SmartScreen) uyarısı çıkarsa** — uygulama ücretli bir sertifikayla
   imzalanmadığı için normaldir:
   - **Ek bilgi** yazısına tıklayın
   - **Yine de çalıştır** düğmesine basın
5. Kurulum sihirbazında **İleri → Kur → Bitir** deyin. Son ekranda "şimdi başlat" kutusu işaretli gelir.
6. Uygulama açılınca ayarlar penceresi görünür. Pencereyi kapatabilirsiniz; uygulama tepsiden çalışmaya devam eder.
   Tepsi ikonunu göremezseniz saatin yanındaki **^** okuna tıklayın, ikonu sürükleyip görev çubuğuna sabitleyebilirsiniz.

> Tarayıcı veya antivirüs dosyayı "yaygın olmayan indirme" diye işaretleyebilir. İmzasız ve ekran kaydı yapan
> programlarda bu olağandır. Dosyayı yalnızca bu depodaki Releases sayfasından indirin.

## Kullanım

| Durum | Tepsi ikonu |
|---|---|
| Fare bekleniyor | Gri nokta |
| Kayıt yapılıyor | **Kırmızı nokta** |
| Kayıt (veya otomatik kayıt) kapalı | Üstü çizili ikon |

- **Tepsi ikonuna çift tıklama**: Ayarlar
- **Sağ tık menüsü**: Kaydı KAPAT/AÇ, otomatik kayıt aç/kapat, kaydı elle başlat/durdur, kayıt klasörünü aç, ayarlar, güncelleme denetimi, çıkış
- **Kısayollar**: `Ctrl+Alt+R` kaydı elle başlat/durdur · `Ctrl+Alt+P` kaydı tamamen kapat/aç · `Ctrl+Alt+N` öğrenme notu ekle
- Kayıtlar varsayılan olarak `Videolar\OtoEkranKayit` klasörüne `Kayit_2026-12-02_16-30-12.mp4` biçiminde kaydedilir

### Nasıl çalışır?

1. Fare en az *hareket hassasiyeti* kadar piksel kıpırdarsa (veya tıklanırsa) kayıt başlar.
2. Her hareket bekleme sayacını sıfırlar.
3. Fare *bekleme süresi* boyunca hiç kıpırdamazsa kayıt biter ve dosya hazırlanır.
4. *Çok kısa kayıtlar* (varsayılan 5 sn'den kısa) otomatik silinir; böylece yanlışlıkla kıpırdayan fare çöp dosya bırakmaz.

> Kayıt, fare kıpırdadıktan yaklaşık 1-2 saniye sonra başlar (kodlayıcının açılması için gereken süre).

## Ayarlar

| Sekme | Ayar | Açıklama |
|---|---|---|
| Genel | Bilgisayar etiketi | Bu bilgisayara verilen ad (örn. Genel Muhasebeci); teslim klasörü adında ve paket başlıklarında görünür, kayıtlar karışmaz (v1.6) |
| Genel | Otomatik kayıt | Fare hareketiyle kaydı aç/kapat |
| Genel | Hareketsiz kalınca bitir (sn) | Varsayılan 60 |
| Genel | Hareket hassasiyeti (piksel) | Varsayılan 5; küçük değer daha hassas |
| Genel | Tıklama / klavye etkinlik sayılsın | Varsayılan: ikisi de evet |
| Genel | Windows ile başlat, kısayollar, bildirimler, güncelleme denetimi, otomatik kurulum | |
| Kayıt | Ekran | Ana monitör, tüm monitörler veya belirli monitör |
| Kayıt | FPS / kalite / çözünürlük ölçeği | Varsayılan 10 FPS, orta kalite, %100 |
| Kayıt | Video kodlayıcı | Otomatik (önerilen), yazılım, NVIDIA, Intel, AMD |
| Kayıt | Mikrofon | Varsayılan kapalı |
| Kayıt | Dosya bölme | Varsayılan 30 dk'da bir yeni dosya (0 = bölme) |
| Öğrenme | Adım kaydı, yazılanları kaydet, görev adı sor | Adım kaydı ve yazılanları kaydet açık; görev adı sorusu kapalı (v1.5) |
| Öğrenme | Teslim klasörü | Adım paketlerinin kopyalanacağı klasör. Boşsa ve Google Drive masaüstü uygulaması kuruluysa Drive'ım\OtoEkranKayit-Teslim kendiliğinden kullanılır (v1.6; "Drive'ı bul" düğmesi veya ayarı kapatma seçeneği var). Paketler `Etiket (BİLGİSAYAR-ADI)` alt klasörüne, bilgisayarın son durumu `durum.json` dosyasına yazılır |
| Öğrenme | Videoları da teslim et, yerelde saklama süresi | Varsayılan kapalı, 30 gün |
| Öğrenme | Ekran okuma testi | Öndeki programın öğe adlarını okuyup rapor yazar |
| Depolama | Kayıt klasörü | Varsayılan `Videolar\OtoEkranKayit` |
| Depolama | Eski kayıtları sil / klasör üst sınırı | Varsayılan kapalı (siz açana kadar hiçbir şey silinmez) |
| Depolama | Boş alan sınırı | Varsayılan 2 GB'tan azsa kayıt almaz |

Ayarlar `%APPDATA%\OtoEkranKayit\settings.json` dosyasında, günlükler `%APPDATA%\OtoEkranKayit\logs` klasöründe tutulur.

## Sorun giderme

- **Kayıt başlamıyor**: Tepsi ikonu üstü çizili olabilir (kayıt kapalı). Sağ tık → *Kaydı AÇ*.
- **Kayıt dosyası çıkmıyor / hata balonu**: Ayarlar → Hakkında → *Günlük klasörünü aç* ile en son günlük dosyasına bakın ve bana gönderin.
- **Oyun / iş dışı uygulama kaydı doldurdu**: Öğrenme modu başlık çubuğu olmayan, okunamayan tam ekran uygulamaları (oyun) otomatik atlar (oturumda `ATLANDI` satırı görünür). Ayarlar → Öğrenme → "Hiç izleme" kutusuna uygulama adlarını (ör. `RelicCardinal, Wow`) yazarak baştan hariç tutabilirsiniz. AnyDesk, uzak masaüstü ve tarayıcılar asla atlanmaz. Aynı noktaya art arda tıklamalar `×N` olarak tek satırda birleşir.
- **Ekran görüntüsü siyah**: Korumalı içerikler (Netflix gibi) ve Windows'un yönetici onay (UAC) ekranı kayda girmez.
- **Mikrofon seçince kayıt açılmıyor**: Mikrofonu "Kapalı" yapın; uygulama bu durumda oturum boyunca sesi otomatik kapatır.
- **Disk doluyor**: Depolama sekmesinden *eski kayıtları sil* veya *klasör üst sınırı* ayarlayın; kaliteyi/FPS'i/çözünürlüğü düşürün.

## Gizlilik ve yasal not

Uygulama ekranı ve adım kayıtlarını **yalnızca bu bilgisayardaki klasöre** (ve sizin seçtiğiniz teslim klasörüne) kaydeder;
internete kendisi hiçbir şey göndermez (tek ağ isteği: güncelleme denetimi/indirme). Kayıt sırasında tepsi ikonu kırmızı olur; uygulama gizli çalışacak şekilde tasarlanmamıştır.
Çalışanların kullandığı bilgisayarlarda kullanacaksanız ilgili kişilere önceden bilgi verilmesi (KVKK aydınlatma yükümlülüğü) gerekir.

## Kaldırma

Başlat menüsü → Ayarlar → Uygulamalar → **OtoEkranKayıt** → Kaldır. Kayıt klasörünüzdeki videolar silinmez.

## Geliştiriciler için

- C# / .NET 8 / Windows Forms; kayıt motoru olarak FFmpeg (`gdigrab`) kullanılır.
- Derleme ve kurulum paketi GitHub Actions ile yapılır (`.github/workflows/build.yml`).
  `vX.Y.Z` biçiminde bir etiket gönderildiğinde otomatik olarak Release oluşturulur.
- Kayıt hattını ekransız doğrulamak için: `OtoEkranKayit.exe --selftest rapor.txt` (adım kaydı, teslim ve envanter de sınanır)
- Sürüm numarası `OtoEkranKayit.csproj` içindeki `<Version>` değerinden gelir; yayın için Actions → *Derle ve Yayınla* → `release_version` girilir.
- Kaynak kod lisansı MIT; FFmpeg GPL — bkz. [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)
