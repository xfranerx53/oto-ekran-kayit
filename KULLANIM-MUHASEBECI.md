# Muhasebeci için kısa kılavuz — "Öğrenme modu"

Bu program, işinizi **sizi yavaşlatmadan** kaydeder; amaç bilgisayarın (Claude'un) aynı işi sizin gibi yapmayı öğrenmesidir.
Siz her zamanki gibi çalışın. Sizden yalnızca iki küçük şey istenir:

## 1) İşe başlarken görev adını yazın
Yeni bir işe başladığınızda sağ alt köşede küçük bir kutu çıkar: **"Hangi işi yapıyorsunuz?"**
Kısa bir ad yazın veya listeden seçin — örnekler: *Satış faturası girişi*, *Cari mutabakat*, *Banka hareketi eşleştirme*.
Çıkmasını beklemek zorunda değilsiniz; kutu 40 saniye sonra kendiliğinden kapanır (30 dakika sonra tekrar sorar).
Elle açmak için: tepsi ikonu → **Öğrenme: görev adı ver…**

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
- Kayıt sırasında tepsi ikonu kırmızıdır. Kaydı geçici durdurmak için `Ctrl+Alt+P` (otomatik kaydı kapatır).
  Adım kaydını tamamen kapatmak için: Ayarlar → Öğrenme → *Adım kaydını aç* kutusunu kaldırın.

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
