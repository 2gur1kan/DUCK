/// <summary>
/// duck'ın animasyon durumları (humanoid ve ileride sprite için ortak isimler)
/// - Idle, Walk, Fly, Talk, Held, Throw: CController durumundan kendiliğinden seçilir
/// - Land, Pet, Eat, Wave, Sleep: tek seferlik ya da özel durumlar (etkileşimler çağırır)
/// - Dance: müzik çalarken ya da elle dans açılınca (klip yoksa avatar kendi dansını üretir)
/// - yeni durumlar listenin sonuna eklenir, kayıtlı veritabanı değerleri kaymasın
/// </summary>
public enum DuckAnim
{
    Idle,
    Walk,
    Fly,
    Talk,
    Held,
    Throw,
    Land,
    Pet,
    Eat,
    Wave,
    Sleep,
    Dance
}
