using UnityEngine;

/// <summary>
/// 전체 볼륨(AudioListener.volume) 접근점. 개발 빌드의 F10 음소거 중에도 설정 메뉴는 원래 볼륨을 읽고 바꾼다.
/// AudioListener.volume 은 AudioMixer 로 나가는 소리까지 전체에 적용되므로 AudioSource / Mixer 설정은 건드리지 않는다.
/// Release 빌드에서는 AudioListener.volume 그대로이다.
/// </summary>
public static class MasterAudio
{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    static float saved = 1f;

    public static bool Muted { get; private set; }

    public static float Volume
    {
        get => Muted ? saved : AudioListener.volume;
        set { if (Muted) saved = value; else AudioListener.volume = value; }
    }

    public static void SetMuted(bool muted)
    {
        if (muted == Muted) return;
        if (muted) saved = AudioListener.volume;
        Muted = muted;
        AudioListener.volume = muted ? 0f : saved;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => SetMuted(false);
#else
    public static float Volume
    {
        get => AudioListener.volume;
        set => AudioListener.volume = value;
    }
#endif
}
