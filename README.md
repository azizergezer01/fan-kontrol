# Fan Kontrol

Monster ve Clevo dizüstülerde sağ ve sol fanı ayrı ayrı, istediğin yüzdede çalıştıran küçük bir Windows programı.

*A small Windows app that sets the left and right fan of Monster/Clevo laptops independently. Turkish interface.*

![Fan Kontrol penceresi](ekran.png)

## Kurulum

[FanKontrol-Setup.exe](FanKontrol-Setup.exe) dosyasını indirip çalıştır. Yönetici izni gerekmez. Dosya dijital imzalı olmadığı için Windows uyarı gösterebilir.

Kaldırmak için: Windows **Ayarlar > Uygulamalar > Fan Kontrol**.

## Özellikler

- Her fan için ayrı yüzde ya da otomatik ayar; iki fana birden hazır ayarlar
- Anlık devir (RPM), işlemci ve ekran kartı sıcaklığı
- Isı koruması: sıcaklık sınırı aşılırsa elle ayarlı fanlar soğuyana kadar %100 döner
- Program kapanırsa ya da çökerse fanlar otomatiğe döner
- Saatin yanında çalışır, istersen Windows ile başlar

## Hangi bilgisayarlarda çalışır?

Üreticinin **Acpi Bridge** sürücüsünün (`ACPI\CLV0001`) kurulu olması gerekir; program kendi sürücüsünü yüklemez. Yalnızca **Monster Abra A7 V12.4** ve Windows 11 üzerinde denendi. Komutlar bu modelin BIOS'undan doğrulandı, başka modellerde farklı olabilir.

> **Uyarı:** Fanları düşük hıza almak bilgisayarı ısıtır; çok düşük yüzdelerde fan tamamen durabilir. Kullanım sorumluluğu sana aittir. Bu proje Monster ya da Clevo ile bağlantılı değildir.

## Derleme

Ek bir şey kurmak gerekmez, Windows'un kendi C# derleyicisi (.NET Framework 4.8) kullanılır:

```
kaynak\derle.cmd
```

`FanKontrol.exe` ve `FanKontrol-Setup.exe` üretilir.

## Lisans

[MIT](LICENSE)
