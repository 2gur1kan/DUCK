# Duck <-> Yüz modülü arayüzü

Duck yüz ifadesini **çizmez**. Yüzle ilgili ne olduğunu üretir ve dış yüz modülüne (ara modül) bildirir.
İfadeyi kendi sistemin uygular; duck senden geri bir şey beklemez (hiçbir yöntem değer döndürmez).

## Bağlanma yolları (ikisi de aynı sinyalleri taşır)

1. **Arayüz:** sahnede bir MonoBehaviour `IDuckFaceProvider` uygularsa `DuckFace` onu kendiliğinden bulur (en geç 5 sn içinde).
   Elle kayıt için: `DuckFace.Instance.Register(sağlayıcı)`.
2. **Static olaylar:** `DuckFace.ModelReady`, `ModelLost`, `EmotionPlayed`, `BaseEmotionChanged`, `ThinkingChanged`, `MouthChanged`.

Tüm çağrılar ana iş parçacığından gelir. Bir sağlayıcıda istisna olursa yalnızca o sağlayıcı etkilenir (aynı hata bir kez uyarılır).

## Sinyaller

| Arayüz yöntemi | Olay | Ne zaman | Parametreler |
|---|---|---|---|
| `OnModelReady(GameObject)` | `ModelReady` | 3D model kurulunca, model değişince; sağlayıcı sonradan kaydedilirse kayıt anında | kurulu model kökü |
| `OnModelLost()` | `ModelLost` | model kalkınca / başka modele geçerken / sprite görünüme dönünce | - |
| `PlayEmotion(emotion, intensity, holdSeconds)` | `EmotionPlayed` | olay, komut ya da cevap metninin duygusu | yoğunluk 0-1, süre sn; süre bitince taban duyguya dönüş sağlayıcının işi |
| `SetBaseEmotion(emotion, intensity)` | `BaseEmotionChanged` | ruh hali değişince (yalnızca değişince) | `Neutral` = taban ifade yok |
| `SetThinking(bool)` | `ThinkingChanged` | cevap beklenirken açılır, cevap gelince kapanır (yalnızca değişince) | - |
| `SetMouth(open01, speaking)` | `MouthChanged` | konuşma sürerken değişince, bitince bir kez (0, false) | açıklık 0-1; konuşma sesi çalarken sesin şiddetinden, sesi yokken cevap uzunluğunca yapay açılıp kapanmadan |

## Duygu sözlüğü (`DuckEmotion`)

`Neutral, Happy, Sad, Angry, Surprised, Sleepy, Thinking` (yeni değerler listenin sonuna eklenir).
Sağlayıcı bilmediği duyguyu yok sayabilir.

## Hangi durumda hangi sinyal

| Durum | Sinyal |
|---|---|
| Okşama, yemek verme (menü, komut, portreye tıklama) | `PlayEmotion(Happy, 1, 3)` |
| Sohbet cevabı (kelimelerden duygu çıkarılırsa; çıkmazsa sinyal yok) | `PlayEmotion(<duygu>, 1, 3)` |
| Sohbet komutları "gülümse / üzül / kızgın ol / şaşır" | `PlayEmotion(Happy / Sad / Angry / Surprised, 1, 4)` |
| Cevap beklerken | `SetThinking(true)` ... `SetThinking(false)` |
| Uyuyor ya da uykulu | `SetBaseEmotion(Sleepy, 1)` |
| Mutlu ruh hali | `SetBaseEmotion(Happy, 0.5)` |
| Üzgün ya da aç ruh hali | `SetBaseEmotion(Sad, 0.5)` |
| Konuşma sesi çalıyor / cevap gösteriliyor | `SetMouth(düzey, true)` |

## Ayar ve test

- Ayarlar > Genel > **Yüz sinyallerini gönder** kapatılınca sinyaller kesilir; son olarak taban duygu `Neutral`, düşünme `false`, ağız `(0, false)` gönderilir.
- Aynı ekrandaki Mutlu / Üzgün / Kızgın / Şaşkın düğmeleri `PlayEmotion` gönderir (modülü denemek için).
- Ayarlar > Tanılama raporunda "Yüz:" satırı sağlayıcı sayısını ve son duyguyu gösterir.
- Sağlayıcı ve olay dinleyicisi yoksa Happy / Surprised tepkileri duck'ın kısa zıplamasına dönüşür.

## Örnek ara modül iskeleti

```csharp
using UnityEngine;

public class BenimYuzModulum : MonoBehaviour, IDuckFaceProvider
{
    public void OnModelReady(GameObject model) { /* kendi sistemini modele bağla */ }
    public void OnModelLost() { }

    public void PlayEmotion(DuckEmotion emotion, float intensity, float holdSeconds)
    {
        // DuckEmotion -> kendi ifade adın; holdSeconds sonra tabana dönmek sende
    }

    public void SetBaseEmotion(DuckEmotion emotion, float intensity) { }
    public void SetThinking(bool on) { }
    public void SetMouth(float open01, bool speaking) { }
}
```

Arayüz yazmadan dinlemek istersen:

```csharp
void OnEnable()  { DuckFace.EmotionPlayed += Duygu; DuckFace.MouthChanged += Agiz; }
void OnDisable() { DuckFace.EmotionPlayed -= Duygu; DuckFace.MouthChanged -= Agiz; }
void Duygu(DuckEmotion e, float yogunluk, float sure) { }
void Agiz(float acik, bool konusuyor) { }
```
