# Üçüncü taraf bileşenler

## FFmpeg
Bu uygulama ekranı yakalamak ve MP4'e kodlamak için **FFmpeg** programını (`ffmpeg\ffmpeg.exe`) ayrı bir
işlem olarak çalıştırır. Kurulum paketindeki FFmpeg, BtbN tarafından derlenen **GPL** sürümüdür
(x264 kodlayıcısını içerir).

- FFmpeg: https://ffmpeg.org — lisans: GNU GPL v3 (bu derleme için)
- Derleme kaynağı: https://github.com/BtbN/FFmpeg-Builds
- FFmpeg lisans metni kurulum klasöründeki `ffmpeg\LICENSE.txt` dosyasındadır.
- FFmpeg kaynak kodu için yukarıdaki adresler geçerlidir.

OtoEkranKayıt'ın kendi kaynak kodu bu depoda MIT lisansıyla yayımlanmıştır; FFmpeg ayrı bir program
olarak çalıştırıldığı için kendi lisansı altındadır.

## .NET
Uygulama Microsoft .NET 8 (Windows Forms) üzerinde çalışır ve çalışma zamanı kurulum paketine dahildir.
Lisans: MIT — https://github.com/dotnet/runtime
