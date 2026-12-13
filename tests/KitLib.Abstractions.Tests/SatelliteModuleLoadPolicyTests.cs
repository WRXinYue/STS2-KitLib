using KitLib.Abstractions.Host;

namespace KitLib.Abstractions.Tests;

public sealed class SatelliteModuleLoadPolicyTests {
    [Fact]
    public void Default_toggles_enable_panel_and_hud() {
        var defaults = SatelliteModuleLoadPolicy.GetDefaultToggles(mobileDefaults: false);
        Assert.True(defaults[KitLibModuleIds.Hud]);
        Assert.True(defaults[KitLibModuleIds.ModPanel]);
        Assert.False(defaults[KitLibModuleIds.Dev]);
    }

    [Fact]
    public void Default_toggles_enable_all_optional_modules_on_mobile() {
        var defaults = SatelliteModuleLoadPolicy.GetDefaultToggles(mobileDefaults: true);
        Assert.True(defaults[KitLibModuleIds.Hud]);
        Assert.True(defaults[KitLibModuleIds.ModPanel]);
        Assert.True(defaults[KitLibModuleIds.Dev]);
    }

    [Fact]
    public void ResolveEnabled_includes_panel_and_hud_without_in_process_modules() {
        var resolved = SatelliteModuleLoadPolicy.ResolveEnabled(
            SatelliteModuleLoadPolicy.GetDefaultToggles());
        Assert.True(resolved[KitLibModuleIds.ModPanel]);
        Assert.True(resolved[KitLibModuleIds.Hud]);
        Assert.False(resolved.ContainsKey(KitLibModuleIds.User));
        Assert.False(resolved.ContainsKey(KitLibModuleIds.Cheat));
    }

    [Fact]
    public void ResolveEnabled_uses_user_toggles_when_provided() {
        var toggles = new Dictionary<string, bool> {
            [KitLibModuleIds.Hud] = true,
            [KitLibModuleIds.ModPanel] = true,
            [KitLibModuleIds.Dev] = false,
        };
        var resolved = SatelliteModuleLoadPolicy.ResolveEnabled(toggles);
        Assert.True(resolved[KitLibModuleIds.Hud]);
        Assert.True(resolved[KitLibModuleIds.ModPanel]);
        Assert.False(resolved[KitLibModuleIds.Dev]);
    }

    [Fact]
    public void ResolveEnabled_skips_dev_when_hud_off_but_keeps_panel() {
        var toggles = new Dictionary<string, bool> {
            [KitLibModuleIds.Hud] = false,
            [KitLibModuleIds.ModPanel] = true,
            [KitLibModuleIds.Dev] = true,
        };
        var resolved = SatelliteModuleLoadPolicy.ResolveEnabled(toggles);
        Assert.True(resolved[KitLibModuleIds.ModPanel]);
        Assert.False(resolved[KitLibModuleIds.Dev]);
    }

    [Fact]
    public void ApplyDependencyRulesToToggles_enabling_dev_enables_hud() {
        var toggles = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) {
            [KitLibModuleIds.Hud] = false,
            [KitLibModuleIds.ModPanel] = false,
            [KitLibModuleIds.Dev] = false,
        };
        SatelliteModuleLoadPolicy.ApplyDependencyRulesToToggles(toggles, KitLibModuleIds.Dev, enabled: true);
        Assert.True(toggles[KitLibModuleIds.Hud]);
        Assert.True(toggles[KitLibModuleIds.Dev]);
    }

    [Fact]
    public void ShouldLoad_requires_dll_and_enabled_flag() {
        var resolved = SatelliteModuleLoadPolicy.ResolveEnabled(null);
        Assert.True(SatelliteModuleLoadPolicy.ShouldLoad(KitLibModuleIds.Hud, resolved, dllExists: true));
        Assert.False(SatelliteModuleLoadPolicy.ShouldLoad(KitLibModuleIds.Hud, resolved, dllExists: false));
        Assert.False(SatelliteModuleLoadPolicy.ShouldLoad(KitLibModuleIds.Dev, resolved, dllExists: true));
    }

    [Fact]
    public void GetDependents_lists_dev_for_hud() {
        var dependents = SatelliteModuleLoadPolicy.GetDependents(KitLibModuleIds.Hud);
        Assert.DoesNotContain(KitLibModuleIds.ModPanel, dependents);
        Assert.Contains(KitLibModuleIds.Dev, dependents);
    }

    [Fact]
    public void IsKnownSatellite_includes_panel_and_excludes_in_process_modules() {
        Assert.True(SatelliteModuleLoadPolicy.IsKnownSatellite(KitLibModuleIds.ModPanel));
        Assert.False(SatelliteModuleLoadPolicy.IsKnownSatellite(KitLibModuleIds.User));
        Assert.False(SatelliteModuleLoadPolicy.IsKnownSatellite(KitLibModuleIds.Cheat));
        Assert.False(SatelliteModuleLoadPolicy.IsToggleable(KitLibModuleIds.Cheat));
        Assert.True(SatelliteModuleLoadPolicy.IsKnownSatellite(KitLibModuleIds.Hud));
    }

    [Fact]
    public void ResolveEnabled_keeps_panel_when_hud_off() {
        var toggles = new Dictionary<string, bool> {
            [KitLibModuleIds.Hud] = false,
            [KitLibModuleIds.ModPanel] = true,
            [KitLibModuleIds.Dev] = false,
        };
        var resolved = SatelliteModuleLoadPolicy.ResolveEnabled(toggles);
        Assert.True(resolved[KitLibModuleIds.ModPanel]);
    }

    [Fact]
    public void GetRelativeDllPath_uses_modules_subdir() {
        Assert.Equal("modules/KitLib.Hud.dll", SatelliteModuleLoadPolicy.GetRelativeDllPath(KitLibModuleIds.Hud));
    }
}
