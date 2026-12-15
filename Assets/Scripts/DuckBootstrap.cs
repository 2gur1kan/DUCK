using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// sahne dosyasını değiştirmeden yeni sistemleri çalışma zamanında ekler
/// - sahnede olmayan sistemler "DuckSystems" nesnesine eklenir; sahnedeki (senin ayarladığın) bileşenlere dokunulmaz
/// - böylece yeni özellikler gelirken MainScene dosyası ezilmez, atadığın model ve veritabanı korunur
/// - yalnızca referans gerektirmeyen sistemler buraya yazılır (font, model gibi atama isteyenler sahnede kalır)
/// </summary>
public static class DuckBootstrap
{
    private const string HostName = "DuckSystems";

    // sıra: tanılama ilk kurulsun ki diğerlerinin günlükleri de yakalansın
    private static readonly Type[] required =
    {
        typeof(DuckDiagnostics),
        typeof(DuckKnowledge),
        typeof(DuckFace),
        typeof(DuckCommands),
        typeof(DuckPerformance),
        typeof(DuckScreen),
        typeof(DuckMood)
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Ensure()
    {
        GameObject host = GameObject.Find(HostName);
        if (host == null) host = new GameObject(HostName);
        foreach (Type t in required)
        {
            if (UnityEngine.Object.FindFirstObjectByType(t) == null) host.AddComponent(t);
        }
    }
}
