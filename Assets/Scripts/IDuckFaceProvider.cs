using UnityEngine;

/// <summary>
/// dış yüz modülünün (ara modül) duck'a bağlanma sözleşmesi
/// - duck yüz ifadesini kendisi çizmez; ne olduğunu bu arayüzle (ya da DuckFace'in static olaylarıyla) bildirir
/// - uygulayan bir MonoBehaviour sahnede varsa DuckFace onu kendiliğinden bulur; ya da DuckFace.Register ile elle kaydedilir
/// - tüm çağrılar ana iş parçacığından gelir; bir çağrıda istisna olursa yalnızca o sağlayıcı etkilenir
/// - duck'ın bu modülden geri bir şey beklediği yok, hiçbir yöntem değer döndürmez
/// </summary>
public interface IDuckFaceProvider
{
    /// <summary>
    /// 3D model kurulunca (ve model değişirse yeniden) çağrılır; sağlayıcı kendi sistemini bu modele bağlar
    /// sağlayıcı sonradan kaydedilirse, model zaten varsa kayıt anında çağrılır
    /// </summary>
    void OnModelReady(GameObject model);

    // model kalkınca ya da başka modele geçilirken (sprite görünüme dönüş dahil)
    void OnModelLost();

    /// <summary>
    /// kısa süreli duygu tepkisi: olay (okşama, yemek, selam), cevabın duygusu, komut ("gülümse")
    /// holdSeconds sonra duck taban duyguya döner; sağlayıcı geri dönüşü kendisi yönetmelidir
    /// intensity 0-1
    /// </summary>
    void PlayEmotion(DuckEmotion emotion, float intensity, float holdSeconds);

    /// <summary>
    /// sürekli taban duygu (ruh haline göre: uykulu, üzgün, mutlu...); Neutral = taban ifade yok
    /// yalnızca değişince çağrılır
    /// </summary>
    void SetBaseEmotion(DuckEmotion emotion, float intensity);

    // cevap beklenirken düşünme yüzü açılır / kapanır (yalnızca değişince)
    void SetThinking(bool on);

    /// <summary>
    /// ağız açıklığı 0-1 ve konuşma var mı; konuşma sesi çalarken sesin şiddetinden, sesi yokken cevap uzunluğunca yapay açılıp kapanmadan üretilir
    /// konuşma sürerken her kare, sessizleşince bir kez (0, false) gelir
    /// </summary>
    void SetMouth(float open01, bool speaking);
}
