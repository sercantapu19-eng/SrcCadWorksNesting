# SrcCadWorks – İlk teknik düzeltme raporu

Tarih: 2026-12-27
Dal: `fix/nesting-geometry-validation`

## Yapılan kaynak kod değişiklikleri

### 1. SmartNestEngine.cs
- İçbükey (concave) konturlarda kullanılan Separating Axis Theorem yaklaşımı kaldırıldı. SAT yalnızca konveks çokgenlerde güvenilir olduğundan içbükey parçalarda hatalı çakışma sonuçları üretebilirdi.
- Çakışma kontrolü; kenar-kesişim, nokta-içeride testi ve kenarlar arası minimum mesafe kontrollerine taşındı.
- Parça aralığı + kerf değeri gerçek kontur kenarları arasındaki minimum mesafede kontrol ediliyor.
- Parça iç konturları (delikler) rotasyon ve yerleştirme sırasında korunuyor.
- DXF çıktısında iç konturlar `SMARTNEST_SHEET_n_HOLES` katmanına yazılıyor.
- Kullanılan malzeme alanı dış kontur alanından iç kontur alanları çıkarılarak hesaplanıyor.
- Sac ölçüsü ve kontur koordinatlarında NaN/Infinity doğrulaması eklendi.

### 2. AutomaticDrawingService.cs
- Model anotasyonu aktarım maskesi kullanıcı gereksinimine göre yalnızca kozmetik diş ve delik çağrısı tipleriyle sınırlandı.
- Genel ölçüler, GTol ve yüzey kalitesi anotasyonları bu aktarım çağrısından çıkarıldı; ölçülendirme ayrı aşamada ele alınmalı.

### 3. Regresyon testleri
- `tests/SmartNestEngineTests.cs` eklendi.
- `tests/Run_SmartNestEngine_Tests.ps1` eklendi.
- Test senaryoları: delik konturunun korunması, net alan, DXF delik katmanı, içbükey U konturunun boşluğuna yerleştirme, parça aralığı.

## Test durumu
- Bu çalışma ortamında Windows + Visual Studio Roslyn + SOLIDWORKS bulunmadığı için PowerShell test runner ve gerçek SOLIDWORKS kabul testleri çalıştırılmadı.
- Bu nedenle PASS sonucu bildirilmemektedir.
- İlk Windows doğrulaması: `powershell -ExecutionPolicy Bypass -File tests/Run_SmartNestEngine_Tests.ps1`
- Ardından mevcut `Run_DxfContourReader_Tests.ps1` ve tam SrcCadWorks x64/.NET Framework 4.8 build çalıştırılmalı.

## Bilinen kapsam sınırları
- Nesting motoru hâlâ grid taramalı yerleştirme kullanıyor; endüstriyel true-shape optimizasyonu / NFP / genetik optimizasyon bu değişiklikte eklenmedi.
- Deliklerin içine başka parçayı yerleştirme henüz desteklenmiyor; iç konturlar korunuyor ancak çakışma hesabı dış kontura göre konservatif.
- Nesting motorunun DXF okuyucu/çıktı entegrasyonunda iç konturların uçtan uca aktarımı ayrıca doğrulanmalı.
- Otomatik Teknik Resim modülünün görünüş sınıflandırma, ana görünüş tercihi, anotasyon çakışması, flat-pattern ve büküm notu akışları henüz düzeltilmedi; bu ilk değişiklik yalnız anotasyon maskesini daraltır.

## Sonraki adımlar
1. Windows testlerini çalıştır ve sonuçları ekle.
2. DXF okuyucunun bir parçanın dış konturu ile tüm iç konturlarını birlikte döndürmesini sağla.
3. Nesting UI/Excel/DXF iş akışında delik konturlarının kaybolmadığını doğrula.
4. Otomatik Teknik Resim görünüş/flat-pattern/ölçü yerleşimi için ayrı regresyon seti oluştur.
5. Gerçek SolidWorks test parçalarıyla kabul testi yap.
