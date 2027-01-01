
# 2025 Robotaksi Simülasyonu Başlatma Kılavuzu

Bu belge, 2025 Robotaksi simülasyonunu başlatmak için gerekli adımları, dosya yapılarını ve bağımlılıkları açıklamaktadır. Simülasyonun çalışması için tüm CMD komutlarının açık olması ve dosyaların doğru şekilde yapılandırılmış olması gerekmektedir. Animasyonun aktif olması durumunda simülasyon, animasyon modunda çalışırr.

---

## Genel Çalışma Koşulları

- Tüm dosya:  
  [Google Drive Klasörü](https://drive.google.com/drive/folders/1UgWUz2wGUSU8krwhM_fA0ZczFLQub-jh?usp=drive_link)

- CMD Komutları: Tüm gerekli Python komutlarının sırasıyla çalıştırılması zorunludur.  
- Animasyon: Animasyon aktifse, simülasyon animasyon modunda çalışır.  
- Bağımlılıklar: Unity projesi ve Python dosyalarının doğru dizinlerde olduğundan emin olun.

---

## Başlatma Adımları

### 1. Python Komutları

#### Dizin: `ogaca-sim/simalson_TCP`

```bash
python WebSocket.py
python main.py
python zed_mini.py
```

* **WebSocket.py**
  Sunucuyu başlatır. Diğer kodların birbirleriyle iletişim kurması için gereklidir.

* **main.py**
  Şerit takibi için görüntü işleme yapar, görüntüyü alır, işler ve sunucuya gönderir.

* **zed_mini.py**
  Unity'deki ZED kameranın açılmasını sağlar.

---

#### Dizin: `ogaca-sim/simalson_TCP/yolov5`

```bash
pip install -r requirements.txt
python main.py
python engel.py
```

* **requirements.txt**
  yolov5 kütüphanelerini indirmeniz gerekir.

* **main.py**
  YOLOv5 modelini çalıştırır. Unity'den TCP üzerinden alınan görüntüyü işler, nesneleri tespit eder ve sunucuya gönderir.

* **engel.py**
  ZED kamerası engel algıladığında verileri işleyip harita ile değerlerden faydalanır.

Referans:
[Google Drive Yolov5 Klasörü](https://drive.google.com/drive/folders/1SSfRK0FFAyV7A-6CsdyrHvj9wFlJ-D8m?usp=drive_link)

---

#### Dizin: `ogaca-sim/harita`

```bash
python main.py
```

* **main.py**
  Harita kodunu açmak için kullanılır. OpenCV ile yolların renklerini ve şeridi algılar, rota planlaması yapar (A* algoritması kullanılır). JSON dosyasından hedef noktayı çeker.

---

## 2. Unity Projesi

* **Dizin:** `ogaca-sim/ogaca-unity/Assets`
* **Unity Sürümü:** 2022.3.61f1
* **Not:** Unity projesini doğrudan çalıştırmak yeterlidir. Proje, tüm yapıyı dolaşacak bir animasyon içerir. Animasyon aktifse simülasyon animasyon modunda çalışır.

---

## Önemli Unity Script'leri

| Script Adı             | Açıklama                                                                                       |
| ---------------------- | ---------------------------------------------------------------------------------------------- |
| `WheelController.cs`   | Karar mekanizması ve tekerleklerin dönmesi için karar verir.                                   |
| `WebSocketClient.cs`   | Soketlerin kontrollü kullanımını sağlar. Bilgisayara bağlı olarak sorun çıkarabilir.           |
| `UnityCameraSender.cs` | Şerit görüntüsünü alır ve TCP üzerinden `main.py`'ye (simalson_TCP) gönderir.                 |
| `TrafikIsikKontrol.cs` | Trafik ışıklarının kırmızı, sarı ve yeşil zamanlamasını kontrol eder.                          |
| `PositionSender.cs`    | Pozisyon verilerini harita koduna gönderir. Not: Virgül/nokta hatasına dikkat edin.            |
| `DecisionMaker.cs`     | Işık, engel, şerit ve yol planı mesajlarına göre aracın kararlarını yönetir.                   |
| `TcpImageSender.cs`    | YOLOv5'e TCP üzerinden görüntü gönderir.                                                       |
| `StereoTcpClient.cs`   | Kameradan görüntü alır, TCP ile sunucuya gönderir ve çarpışma durumunda kaçınma komutu yollar. |

---

## Önemli Notlar

* **Başlatma sırası:** Python dosyalarının sırasına dikkat edin, önce `WebSocket.py` çalıştırılmalıdır.
* **Virgül/Nokta Hatası:** `PositionSender.cs` dosyasındaki sayısal verilerde nokta (.) kullanılmalıdır, virgül (,) hata oluşturabilir.
* **Performans:** `WebSocketClient.cs` dosyası bilgisayara göre farklı performans gösterebilir.
* **Animasyon:** Simülasyon animasyon modunda da çalışabilir.
* **GitHub:** Bu doküman doğrudan README.md olarak projeye eklenebilir.

---

## Sorun Giderme

* Tüm Python dosyalarının doğru dizinlerde olduğundan emin olun.
* Unity projesini 2022.3.61f1 sürümünde açın.
* TCP bağlantılarında problem yaşarsanız, ağ yapılandırmasını kontrol edin.
* Python bağımlılıklarını eksiksiz yüklediğinizden emin olun.
* `PositionSender.cs` dosyasındaki sayı formatına dikkat edin (nokta/virgül).

---

### Simülasyon Tanıtım Videosu

[Simülasyon](./örnek-görüntu/sim.mp4)
*Şekil 3: Simülasyon tanıtım videosu için görsele tıklayın.*

---

**İyi çalışmalar!**

## Lisans ve izin

Telif hakkı (c) 2027 Muhammed Okbi. Bu proje [Muhammed Okbi Lisansı 1.0](LICENSE) ile paylaşılır.

- **Kişisel kullanım:** ticari olmayan, kendi başına kullanım serbesttir.
- **Okul, üniversite, araştırma ve kurumlar:** ya Muhammed Okbi adı görünür biçimde yazılır ya da önceden yazılı izin alınır.
- **Paylaşma:** değiştirilmiş olsa bile her kopyada lisans ve şu satır kalır:
  `Copyright (c) 2027 Muhammed Okbi (https://github.com/Muhammedokbi)`
- **Ticari kullanım:** para kazanmak için veya şirkette kullanmadan önce yazılı izin şarttır.
- **İzin için iletişim:** [https://muhammedokbi.github.io/profile/](https://muhammedokbi.github.io/profile/)
- Başkalarına ait kütüphane, model, görsel ve yazı tipleri bu lisansa girmez, kendi lisanslarında kalır. Başkasına ait olanlar: `ogaca-sim/harita/venv` ve `ogaca-sim/harita/myenv` içindeki Python paketleri, Unity paketleri.

**English:** Personal noncommercial use is free. Schools, universities, researchers and institutions must either visibly credit Muhammed Okbi or get prior written permission. Shared copies must keep the license and the copyright line above. Commercial use needs prior written permission: [contact](https://muhammedokbi.github.io/profile/). Third-party parts keep their own licenses.
