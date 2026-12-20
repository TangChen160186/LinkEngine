namespace LinkEngine.Rendering;

/// <summary>Renderer-agnostic snapshot of the first-person HUD, produced by RuntimeWorld and drawn by the UI layer.</summary>
public sealed class FpsHudState
{
    public bool Active { get; set; }
    public bool PointerCaptured { get; set; }
    public bool Paused { get; set; }
    public int Score { get; set; }
    public int TargetsAlive { get; set; }
    public int TargetsTotal { get; set; }
    public int Ammo { get; set; }
    public int MagazineSize { get; set; }
    public bool Reloading { get; set; }
    /// <summary>0 at reload start, 1 when ready.</summary>
    public float ReloadProgress { get; set; }
    /// <summary>1 → 0 fade for the hit marker timers.</summary>
    public float HitMarker { get; set; }
    public float KillMarker { get; set; }
    /// <summary>True when the shot ray currently hits a live target.</summary>
    public bool OnTarget { get; set; }
    /// <summary>Crosshair gap multiplier (1 idle, larger while moving or firing).</summary>
    public float CrosshairSpread { get; set; } = 1f;
    public int ShotsFired { get; set; }
    public int ShotsHit { get; set; }
    public float Accuracy => ShotsFired > 0 ? Math.Clamp(ShotsHit / (float)ShotsFired, 0f, 1f) : 0f;
    public string Announcement { get; set; } = "";
    public float AnnouncementTimer { get; set; }
    public float AnnouncementDuration { get; set; }
    public string WeaponName { get; set; } = "PULSE RIFLE";
}
