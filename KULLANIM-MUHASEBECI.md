# Muhasebeci için kısa kılavuz — "Öğrenme modu"

Bu program, işinizi **sizi yavaşlatmadan** kaydeder; amaç bilgisayarın (Claude'un) aynı işi sizin gibi yapmayı öğrenmesidir.
Siz her zamanki gibi çalışın. Sizden istenebilecek iki küçük şey var (ikisi de isteğe bağlıdır):

## 1) Görev adı (isteğe bağlı)
v1.5'ten itibaren program "Hangi işi yapıyorsunuz?" diye **sormaz**; yalnızca kayıt alır, görev adı klasör adına "Genel" olarak yazılır.
İsterseniz yine de ad verebilirsiniz: tepsi ikonu → **Öğrenme: görev adı ver…** (örnekler: *Satış faturası girişi*, *Cari mutabakat*).
Soruyu geri açmak için: Ayarlar → Öğrenme → **Yeni işe başlarken görev adını sor**.

## 2) Önemli bir kural/neden varsa not düşün — `Ctrl+Alt+N`
Bilgisayar *ne yaptığınızı* görür ama *neden öyle yaptığınızı* göremez. Bu yüzden en değerli şey kısa notlardır:

- "Tutar 5.000 TL'nin üstündeyse müdüre sorulur."
- "Bu müşterinin vadesi her zaman 45 gün."
- "KDV oranı ürün grubuna göre seçilir; poşet için %20."
- "Hata verirse önce cari kartını kontrol ederim."

Kutuya yazıp **Tamam**'a basın; o anki ekran görüntüsüyle birlikte kaydedilir.

## İşiniz bitince
Tepsi ikonu → **Öğrenme: görevi bitir** (zorunlu değil; 3 dakika işlem yapmazsanız oturum kendiliğinden kapanır).

## Neler kaydedilir, neler kaydedilmez?
- Kaydedilir: tıklamalar, yazılanlar, hangi pencerede olduğunuz, ekran görüntüleri, notlarınız.
- **Şifre alanlarına yazılanlar kaydedilmez.**
- Çalışma saatleri tanımlıysa (Ayarlar → Genel) program sadece o gün ve saatlerde kayıt alır; dışında tepsi ikonu gri olur ve "Çalışma saati dışı" yazar.
- Kayıt sırasında tepsi ikonu kırmızıdır. Kaydı durdurmak için `Ctrl+Alt+P` veya sağ tık → **Kaydı KAPAT**
  (video ve adım kaydı birlikte durur; siz açana kadar kapalı kalır).
  Yalnızca adım kaydını kapatmak için: Ayarlar → Öğrenme → *Adım kaydını aç* kutusunu kaldırın.

---

## Teknik not: paket biçimi (Claude için)

Teslim klasöründe bilgisayar adıyla bir klasör açılır:

```
<teslim klasörü>/<BİLGİSAYAR-ADI>/
  OKU-BENI.md
  envanter.md / envanter.json         ← hangi gün, hangi görev, kaç olay
  2026-12-02/
    141530_Satış faturası girişi/
      adimlar.md                       ← okunacak ana dosya
      adimlar.jsonl                    ← aynı olaylar, makine okunabilir
      oturum.json                      ← özet (süre, sayılar, aynı saatteki video dosya adları)
      shots/0001.jpg ...               ← olay numarasıyla aynı adlı ekran görüntüleri
  _testler/                            ← "Ekran okuma testi" raporları
  videolar/                            ← (isteğe bağlı) ham videolar
```

`adimlar.md` satırları: `TIK`, `ÇİFT TIK`, `YAZILDI`, `PENCERE`, `NOT`, `GÖREV`. Tıklamada Windows'un okuyabildiği öğe bilgisi
(tür, ad, kimlik, sınıf, değer, üst öğeler) de yazılır; okunamıyorsa yalnızca konum ve ekran görüntüsü vardır.
