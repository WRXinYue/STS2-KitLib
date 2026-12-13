namespace KitLib;

using System.Reflection;
using KitLib.Abstractions.Compat;
using MegaCrit.Sts2.Core.Debug;

internal static class Sts2RuntimeProfile {
    public static Sts2GameProfile Current { get; private set; } = Sts2GameProfile.Unknown;
    public static Sts2Platform Platform { get; private set; } = Sts2Platform.Unknown;
    public static string? RawVersion { get; private set; }
    public static bool IsSupported { get; private set; }

    public static bool AllowHighRiskModules { get; private set; }

    public static void Initialize() {
        RawVersion = ReleaseInfoManager.Instance.ReleaseInfo?.Version;
        Platform = DetectPlatform();
        Current = Sts2ProfileMap.Resolve(RawVersion, Platform);
        IsSupported = Current != Sts2GameProfile.Unknown;

        var target = typeof(Sts2RuntimeProfile).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "KitLib.Sts2Target")?.Value;
        AllowHighRiskModules = IsSupported && RuntimePatchPolicy.Matches(RawVersion, target);
        if (!AllowHighRiskModules)
            MainFile.Logger.Warn($"Unverified STS2 build {RawVersion ?? "?"} for target {target ?? "?"}. " +
                "Cheat and Dev patches disabled. Use a KitLib bundle matching the game version.");

        MainFile.Logger.Info(
            $"STS2 profile={Current} version={RawVersion ?? "?"} platform={Platform} supported={IsSupported} target={target ?? "?"} gameplayPatches={AllowHighRiskModules}");
    }

    static Sts2Platform DetectPlatform() {
        if (OperatingSystem.IsAndroid())
            return Sts2Platform.Android;
        if (OperatingSystem.IsWindows())
            return Sts2Platform.Windows;
        if (OperatingSystem.IsMacOS())
            return Sts2Platform.macOS;
        if (OperatingSystem.IsLinux())
            return Sts2Platform.Linux;
        return Sts2Platform.Unknown;
    }
}
