using System;
using Godot;
using KitLib.Abstractions.Modding;
using KitLib.Host;
using KitLib.ModPanel.Icons;
using KitLib.Settings;
using KitLib.Steam;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
namespace KitLib.UI;

public static partial class ModPanelUI {
    private static MegaRichTextLabel CreateInlineDescription(string text) {
        var label = CreateHeaderLabel(text, 16, HorizontalAlignment.Left, ModPanelUiPalette.RichTextSecondary);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return label;
    }

    internal static MegaRichTextLabel CreateModStatusDescription(string statusText)
        => CreateInlineDescription(statusText);
    internal static Color ResolveLoadStatusColor(ModEntryLoadStatus status) => status switch {
        ModEntryLoadStatus.Loaded => ModPanelUiPalette.LabelPrimary,
        ModEntryLoadStatus.Failed => ModPanelUiPalette.CompatWarning,
        ModEntryLoadStatus.Disabled or ModEntryLoadStatus.DisabledDuplicate
            or ModEntryLoadStatus.AddedAtRuntime => new Color(0.55f, 0.52f, 0.48f, 0.95f),
        _ => new Color(0.62f, 0.52f, 0.72f, 0.95f),
    };

    /// <summary>
    /// <para xml:lang="en">Row title color from load state and the live settings toggle (grey states stay grey; a grey
    /// row with a pending restart gets an amber icon badge instead).</para>
    /// <para xml:lang="zh-CN">依据加载状态与当前设置开关取行标题颜色（灰色状态保持灰色，待重启的灰色行改用琥珀色图标角标）。</para>
    /// </summary>
    internal static Color ResolveSidebarModTitleColor(ModEntryLoadStatus status, bool settingsEnabled)
        => status == ModEntryLoadStatus.Loaded && !settingsEnabled
            ? ModPanelUiPalette.PendingRestartAmber
            : ResolveLoadStatusColor(status);

    /// <summary>
    /// <para xml:lang="en">True when a grey row needs an amber icon badge: enabled in settings but absent from this
    /// launch (disabled mod turned on, or mod detected after load).</para>
    /// <para xml:lang="zh-CN">灰色行何时需要琥珀色图标角标：设置已启用但本局未加载（停用模组被开启，或加载后才探测到的模组）。</para>
    /// </summary>
    internal static bool ShouldShowPendingRestartBadge(ModEntryLoadStatus status, bool settingsEnabled)
        => settingsEnabled
           && (status == ModEntryLoadStatus.Disabled || status == ModEntryLoadStatus.AddedAtRuntime);
    internal static void ApplySidebarModGroupInnerRowStyle(StyleBoxFlat box, bool selected, bool pressed,
        bool focused = false) {
        var a = ModPanelUiMetrics.SidebarModListSubtleAlpha;
        var stripWhite = new Color(1f, 1f, 1f, a);
        if (pressed && selected)
            stripWhite = new Color(1f, 1f, 1f, a * 0.75f);
        var dimLine = new Color(1f, 1f, 1f, a);
        Color modGroupBg;
        Color bottomColor;
        int bottomBorderW;
        if (selected) {
            modGroupBg = stripWhite;
            bottomColor = Colors.Transparent;
            bottomBorderW = 0;
        }
        else if (focused) {
            modGroupBg = new Color(1f, 1f, 1f, a * 0.55f);
            bottomColor = Colors.Transparent;
            bottomBorderW = 0;
        }
        else {
            modGroupBg = Colors.Transparent;
            bottomColor = dimLine;
            bottomBorderW = ModPanelUiMetrics.SidebarModListBottomBorderWidth;
        }
#if DEBUG
        var preview = ModPanelPreview.Current;
        if (selected && preview.SelectedBackground is { } previewBackground) {
            if (pressed)
                previewBackground.A *= 0.75f;
            modGroupBg = previewBackground;
        }
#endif
        box.BgColor = modGroupBg;
        if (selected) {
#if DEBUG
            box.BorderColor = preview.SelectedAccent ?? ModPanelUiPalette.SidebarModActiveAccent;
#else
            box.BorderColor = ModPanelUiPalette.SidebarModActiveAccent;
#endif
            box.BorderWidthLeft = (int)ModPanelUiMetrics.SidebarModAccentBarWidth;
            box.BorderWidthTop = 0;
            box.BorderWidthRight = 0;
            box.BorderWidthBottom = 0;
        }
        else {
            box.BorderColor = bottomColor;
            box.BorderWidthLeft = 0;
            box.BorderWidthTop = 0;
            box.BorderWidthRight = 0;
            box.BorderWidthBottom = bottomBorderW;
        }
        box.CornerRadiusTopLeft = 0;
        box.CornerRadiusTopRight = 0;
        box.CornerRadiusBottomRight = 0;
        box.CornerRadiusBottomLeft = 0;
        box.ShadowSize = 0;
        box.ContentMarginLeft = 0;
        box.ContentMarginTop = 0;
        box.ContentMarginRight = 0;
        box.ContentMarginBottom = 0;
    }
    private static StyleBoxFlat CreateTransparentPanelStyle() {
        return new StyleBoxFlat {
            BgColor = Colors.Transparent,
            BorderColor = Colors.Transparent,
            BorderWidthLeft = 0,
            BorderWidthTop = 0,
            BorderWidthRight = 0,
            BorderWidthBottom = 0,
            ShadowSize = 0,
            ContentMarginLeft = 0,
            ContentMarginTop = 0,
            ContentMarginRight = 0,
            ContentMarginBottom = 0,
        };
    }
    private static ColorRect CreateSidebarScrollTopDivider() {
        var a = ModPanelUiMetrics.SidebarModListSubtleAlpha;
        var alpha = Mathf.Clamp(a * 2.15f, 0.052f, 0.10f);
        return new ColorRect {
            CustomMinimumSize = new Vector2(0f, ModPanelUiMetrics.SidebarScrollTopDividerHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = new Color(1f, 1f, 1f, alpha),
        };
    }
    private static StyleBoxFlat CreateGithubShieldStyle(Color borderTint) {
        return new StyleBoxFlat {
            BgColor = new Color(0.07f, 0.065f, 0.058f, 0.94f),
            BorderColor = new Color(borderTint.R, borderTint.G, borderTint.B, 0.5f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomRight = 4,
            CornerRadiusBottomLeft = 4,
            ContentMarginLeft = 0,
            ContentMarginTop = 0,
            ContentMarginRight = 0,
            ContentMarginBottom = 0,
            ShadowSize = 0,
        };
    }

    private static PanelContainer WrapGithubShield(Control content, Color borderTint, string? tooltip = null) {
        var chip = new PanelContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            TooltipText = tooltip ?? "",
        };
        chip.AddThemeStyleboxOverride("panel", CreateGithubShieldStyle(borderTint));
        var pad = new MarginContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        pad.AddThemeConstantOverride("margin_left", 5);
        pad.AddThemeConstantOverride("margin_right", 5);
        pad.AddThemeConstantOverride("margin_top", 2);
        pad.AddThemeConstantOverride("margin_bottom", 2);
        // Fixed content height keeps every shield chip visually aligned regardless of icon or text.
        var holder = new VBoxContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
            CustomMinimumSize = new Vector2(0f, 17f),
        };
        holder.AddChild(content);
        pad.AddChild(holder);
        chip.AddChild(pad);
        return chip;
    }

    private static (Color Tint, Color Text, ImageTexture? Icon) ResolveModSourceVisual(ModEntrySource source) {
        if (source == ModEntrySource.SteamWorkshop) {
            var tint = new Color(0.45f, 0.72f, 0.95f, 0.95f);
            return (tint, tint, MdiIcon.Steam.Texture(12, tint));
        }
        var local = ModPanelUiPalette.RichTextSecondary;
        return (local, local, MdiIcon.FolderOpen.Texture(12, local));
    }

    internal static PanelContainer CreateModSourceChip(ModEntrySource source, string? installPath = null) {
        var (tint, _, icon) = ResolveModSourceVisual(source);
        var row = new HBoxContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        row.AddThemeConstantOverride("separation", 4);
        if (icon != null) {
            row.AddChild(new TextureRect {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Texture = icon,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(12f, 12f),
            });
        }
        var canOpen = !string.IsNullOrWhiteSpace(installPath) && System.IO.Directory.Exists(installPath);
        var chip = WrapGithubShield(row, tint, canOpen ? installPath : "");
        if (!canOpen)
            return chip;

        chip.MouseFilter = Control.MouseFilterEnum.Stop;
        chip.FocusMode = Control.FocusModeEnum.None;
        chip.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        chip.GuiInput += ev => {
            if (ev is not InputEventMouseButton mb || !mb.Pressed || mb.ButtonIndex != MouseButton.Left)
                return;
            if (!ModPanelInstallSource.TryOpenInstallFolder(installPath))
                return;
            chip.GetViewport()?.SetInputAsHandled();
        };
        return chip;
    }

    internal static PanelContainer? CreateSidebarModListVersionChip(string? version) {
        if (string.IsNullOrWhiteSpace(version))
            return null;
        var badge = ModPanelModBanner.FormatVersionBadgeText(version);
        if (badge.Length == 0)
            return null;
        var label = new Label {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = badge,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            LabelSettings = new LabelSettings {
                FontSize = ModPanelUiMetrics.SidebarModListVersionBadgeFontSize,
                FontColor = ModPanelUiPalette.SidebarModActiveAccent,
            },
        };
        KitLibLocaleFonts.ApplyControl(label);
        return WrapGithubShield(label, ModPanelUiPalette.SidebarModActiveAccent, badge);
    }

    internal static PanelContainer? CreateDetailInstallSizeChip(string? installPath) {
        var label = ModInstallSizeHelper.FormatDetailLabel(installPath);
        if (string.IsNullOrWhiteSpace(label))
            return null;
        var text = new Label {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = label,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            LabelSettings = new LabelSettings {
                FontSize = ModPanelUiMetrics.SidebarModListVersionBadgeFontSize,
                FontColor = ModPanelUiPalette.RichTextSecondary,
            },
        };
        KitLibLocaleFonts.ApplyControl(text);
        return WrapGithubShield(text, ModPanelUiPalette.RichTextSecondary, label);
    }

    internal static PanelContainer? CreateSidebarModListLoadStatusChip(ModEntryLoadStatus status) {
        if (status is ModEntryLoadStatus.Loaded or ModEntryLoadStatus.None)
            return null;
        var statusText = ModPanelInstallSource.FormatLoadStatus(status);
        var statusColor = ResolveLoadStatusColor(status);
        var label = new Label {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = statusText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            LabelSettings = new LabelSettings {
                FontSize = ModPanelUiMetrics.SidebarModListVersionBadgeFontSize,
                FontColor = statusColor,
            },
        };
        KitLibLocaleFonts.ApplyControl(label);
        return WrapGithubShield(label, statusColor, statusText);
    }

    internal static ModHarmonyPatchStats? QueryHarmonyStats(string modId, string? installPath) {
        if (KitLibPanelUiOps.QueryModHarmonyPatchStats == null || string.IsNullOrWhiteSpace(modId))
            return null;
        return KitLibPanelUiOps.QueryModHarmonyPatchStats(modId, installPath);
    }

    internal static PanelContainer? CreateHarmonyPatchChip(ModHarmonyPatchStats stats) {
        var text = string.Format(I18N.T("modpanel.harmony.patches", "{0} patches"), stats.PatchOperations);
        return CreateHarmonyStatChip(text);
    }

    internal static PanelContainer? CreateHarmonyMethodsChip(ModHarmonyPatchStats stats) {
        var text = string.Format(I18N.T("modpanel.harmony.methods", "{0} methods"), stats.PatchedMethods);
        return CreateHarmonyStatChip(text);
    }

    internal static PanelContainer? CreateHarmonyOwnersChip(ModHarmonyPatchStats stats) {
        if (stats.HarmonyOwnerCount <= 0)
            return null;
        var text = string.Format(I18N.T("modpanel.harmony.owners", "{0} owners"), stats.HarmonyOwnerCount);
        var tooltip = stats.OwnerIds.Count > 0 ? string.Join("\n", stats.OwnerIds) : text;
        return CreateHarmonyStatChip(text, tooltip);
    }

    private static PanelContainer CreateHarmonyStatChip(string text, string? tooltip = null) {
        var label = new Label {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            LabelSettings = new LabelSettings {
                FontSize = ModPanelUiMetrics.SidebarModListVersionBadgeFontSize,
                FontColor = ModPanelUiPalette.RichTextSecondary,
            },
        };
        KitLibLocaleFonts.ApplyControl(label);
        return WrapGithubShield(label, ModPanelUiPalette.RichTextSecondary, tooltip ?? text);
    }

    internal static Button CreateHarmonyInspectButton(Control popupHost, string modId, string? installPath, string displayName) {
        var normalColor = ModPanelUiPalette.RichTextSecondary;
        var focusedColor = Colors.White;
        var duration = 0.25f;

        var btn = new Button {
            Flat = true,
            FocusMode = Control.FocusModeEnum.All,
            CustomMinimumSize = new Vector2(28f, 28f),
            TooltipText = I18N.T("modpanel.harmony.inspect", "View Harmony patch report"),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Icon = MdiIcon.Magnify.Texture(16, Colors.White),
            SelfModulate = normalColor
        };
        btn.AddThemeConstantOverride("h_separation", 0);
        btn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

        void TweenTo(Color target) => btn.CreateTween()
            .TweenProperty(btn, "self_modulate", target, duration)
            .SetTrans(Tween.TransitionType.Expo)
            .SetEase(Tween.EaseType.Out);

        btn.MouseEntered += () => TweenTo(focusedColor);
        btn.MouseExited += () => TweenTo(normalColor);
        btn.FocusEntered += () => TweenTo(focusedColor);
        btn.FocusExited += () => { if (!btn.IsHovered()) TweenTo(normalColor); };
        btn.Pressed += () => ModHarmonyDetailPopup.Show(popupHost, modId, installPath, displayName);
        return btn;
    }

    private const string WorkshopUpdateChipName = "WorkshopUpdateAvailableChip";
    private static string? _currentSelectionKey;
    private static string BuildSelectionKey(string? modId, ModEntrySource source) => $"{source}|{modId}";

    internal static void UpdateDetailBannerMetaChips(HBoxContainer row, string? version, ModEntrySource source,
        ModEntryLoadStatus loadStatus, string? installPath, string? modId = null, Control? popupHost = null, string? displayName = null) {
        ArgumentNullException.ThrowIfNull(row);

        _currentSelectionKey = BuildSelectionKey(modId, source);

        foreach (Node child in row.GetChildren())
            child.QueueFree();

        var versionChip = CreateSidebarModListVersionChip(version);
        row.AddChildSafely(versionChip);
        row.AddChild(CreateModSourceChip(source, installPath));
        row.AddChildSafely(CreateSidebarModListLoadStatusChip(loadStatus));
        row.AddChildSafely(CreateDetailInstallSizeChip(installPath));
        AddWorkshopUpdateChips(row, modId, source);

        if (!string.IsNullOrWhiteSpace(modId) && popupHost != null && loadStatus == ModEntryLoadStatus.Loaded) {
            var stats = QueryHarmonyStats(modId, installPath);
            if (stats == null)
                return;

            row.AddChild(CreateHarmonyPatchChip(stats.Value));
            row.AddChild(CreateHarmonyMethodsChip(stats.Value));
            row.AddChildSafely(CreateHarmonyOwnersChip(stats.Value));
            row.AddChild(CreateHarmonyInspectButton((Control)popupHost, modId, installPath, displayName ?? modId));
        }
    }

    internal static PanelContainer CreateModUpdateChip(string text, Color color, string? tooltip) {
        var label = new Label {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            LabelSettings = new LabelSettings {
                FontSize = ModPanelUiMetrics.SidebarModListVersionBadgeFontSize,
                FontColor = color,
            },
        };
        KitLibLocaleFonts.ApplyControl(label);
        return WrapGithubShield(label, color, tooltip);
    }

    private static void AddWorkshopUpdateChips(HBoxContainer row, string? modId, ModEntrySource source) {
        if (source != ModEntrySource.SteamWorkshop || string.IsNullOrWhiteSpace(modId))
            return;
        var mod = ModPanelModBanner.TryFindMod(modId);
        if (ModWorkshopIds.Resolve(mod) is not ulong wid)
            return;
        var local = ModWorkshopUpdateService.GetLocalUpdateTime(wid);
        if (local is DateTimeOffset localTs) {
            row.AddChild(CreateModUpdateChip(
                string.Format(I18N.T("modpanel.update.updated", "Updated {0}"), localTs.ToString("yyyy-MM-dd")),
                ModPanelUiPalette.RichTextSecondary,
                localTs.ToString("yyyy-MM-dd HH:mm")));
        }
        _ = QueueUpdateAvailableChipAsync(row, modId, source, wid,
            ModWorkshopUpdateService.GetOnlineUpdateTimeAsync(wid));
    }

    private static async Task QueueUpdateAvailableChipAsync(HBoxContainer row, string modId, ModEntrySource source,
        ulong wid, Task<uint?> onlineQuery) {
        _ = await onlineQuery;
        var target = row;
        Callable.From(() => {
            if (!GodotObject.IsInstanceValid(target) || !target.IsInsideTree())
                return;
            if (_currentSelectionKey != BuildSelectionKey(modId, source))
                return;
            if (!ModWorkshopUpdateService.IsUpdateAvailable(wid))
                return;
            foreach (Node child in target.GetChildren()) {
                if (child.Name == WorkshopUpdateChipName)
                    return;
            }
            var chip = CreateModUpdateChip(I18N.T("modpanel.update.available", "Update available"),
                ModPanelUiPalette.CompatWarning, null);
            chip.Name = WorkshopUpdateChipName;
            target.AddChild(chip);
        }).CallDeferred();
    }
    private static StyleBoxFlat CreateModSidebarPreviewFrameStyle() {
        return new StyleBoxFlat {
            BgColor = Colors.Transparent,
            BorderColor = Colors.Transparent,
            BorderWidthLeft = 0,
            BorderWidthTop = 0,
            BorderWidthRight = 0,
            BorderWidthBottom = 0,
            CornerRadiusTopLeft = ModPanelUiMetrics.CornerRadius,
            CornerRadiusTopRight = ModPanelUiMetrics.CornerRadius,
            CornerRadiusBottomRight = ModPanelUiMetrics.CornerRadius,
            CornerRadiusBottomLeft = ModPanelUiMetrics.CornerRadius,
            ContentMarginLeft = 0,
            ContentMarginTop = 0,
            ContentMarginRight = 0,
            ContentMarginBottom = 0,
        };
    }
    internal static MegaRichTextLabel CreateSidebarWrapLabel(int fontSize, HorizontalAlignment alignment,
        VerticalAlignment verticalAlignment = VerticalAlignment.Top) {
        var label = new MegaRichTextLabel {
            BbcodeEnabled = true,
            AutoSizeEnabled = false,
            ScrollActive = false,
            HorizontalAlignment = alignment,
            VerticalAlignment = verticalAlignment,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            IsHorizontallyBound = true,
            FitContent = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        label.AddThemeFontSizeOverride("normal_font_size", fontSize);
        label.AddThemeFontSizeOverride("bold_font_size", fontSize);
        label.AddThemeFontSizeOverride("italics_font_size", fontSize);
        label.AddThemeFontSizeOverride("bold_italics_font_size", fontSize);
        label.AddThemeFontSizeOverride("mono_font_size", fontSize);
        ApplyMegaRichTextFontOverrides(label);
        label.MinFontSize = Math.Min(fontSize, 16);
        label.MaxFontSize = fontSize;
        return label;
    }
    private static MegaRichTextLabel CreateHeaderLabel(string text, int fontSize, HorizontalAlignment alignment,
        Color textModulate) {
        var label = new MegaRichTextLabel {
            BbcodeEnabled = true,
            AutoSizeEnabled = false,
            FitContent = true,
            ScrollActive = false,
            ClipContents = false,
            FocusMode = Control.FocusModeEnum.None,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = alignment,
            IsHorizontallyBound = true,
            Modulate = textModulate,
        };
        label.AddThemeFontSizeOverride("normal_font_size", fontSize);
        label.AddThemeFontSizeOverride("bold_font_size", fontSize);
        label.AddThemeFontSizeOverride("italics_font_size", fontSize);
        label.AddThemeFontSizeOverride("bold_italics_font_size", fontSize);
        label.AddThemeFontSizeOverride("mono_font_size", fontSize);
        ApplyMegaRichTextFontOverrides(label);
        label.MinFontSize = Math.Max(14, fontSize - 3);
        label.MaxFontSize = fontSize;
        label.SetTextAutoSize(text);
        return label;
    }
    /// <summary>MegaRichTextLabel asserts font overrides at ready; then swap in locale fonts (CJK, etc.).</summary>
    internal static void ApplyMegaRichTextFontOverrides(MegaRichTextLabel label) =>
        KitLibLocaleFonts.ApplyMegaRichText(label);
    internal static void ApplyDevModeTabButtonStyle(Button b, bool selected) {
        var accent = ModPanelUiPalette.SidebarModActiveAccent;
        var selectedFill = new Color(accent.R, accent.G, accent.B, 0.20f);
        var flat = new StyleBoxFlat {
            BgColor = selected ? selectedFill : new Color(1f, 1f, 1f, 0.10f),
            BorderColor = selected ? new Color(accent.R, accent.G, accent.B, 0.88f) : KitLibTheme.PanelBorder,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 2,
            ContentMarginBottom = 2,
        };
        b.AddThemeStyleboxOverride("normal", flat);
        var hover = (StyleBoxFlat)flat.Duplicate();
        hover.BgColor = selected
            ? new Color(accent.R, accent.G, accent.B, 0.30f)
            : KitLibTheme.ButtonBgHover;
        b.AddThemeStyleboxOverride("hover", hover);
        b.AddThemeStyleboxOverride("pressed", hover);
        var focus = (StyleBoxFlat)hover.Duplicate();
        focus.BorderColor = new Color(accent.R, accent.G, accent.B, 0.88f);
        focus.BorderWidthLeft = focus.BorderWidthTop = focus.BorderWidthRight = focus.BorderWidthBottom = 2;
        b.AddThemeStyleboxOverride("focus", focus);
        b.AddThemeStyleboxOverride("disabled", flat);
        b.AddThemeFontSizeOverride("font_size", 13);
        b.AddThemeColorOverride("font_color", selected ? KitLibTheme.TextPrimary : KitLibTheme.TextSecondary);
        KitLibLocaleFonts.ApplyControl(b);
    }
    internal static Button CreateDevModePageTab(string pageId, string label, bool selected, Action onSelect) {
        var b = new Button {
            Text = label,
            ToggleMode = false,
            FocusMode = Control.FocusModeEnum.All,
            MouseDefaultCursorShape = Control.CursorShape.Arrow,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming,
            ClipText = false,
        };
        b.SetMeta("pageId", pageId);
        ApplyDevModeTabButtonStyle(b, selected);
        b.Pressed += onSelect;
        return b;
    }
    private const string ScopeStripTweenMeta = "dm_scope_tw";
    /// <summary>Bottom-left sidebar blurb: scope, wiring, and disclaimer (DevMode-owned shell, not Ritsu core).</summary>
    private static Control CreateModPanelScopeInfoStrip() {
        var accent = ModPanelUiPalette.SidebarModActiveAccent;
        var chrome = new StyleBoxFlat {
            BgColor = new Color(0.055f, 0.052f, 0.048f, 0.98f),
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            ShadowSize = 0,
        };
        var wrap = new PanelContainer {
            Name = "ModPanelScopeBlurb",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        wrap.AddThemeStyleboxOverride("panel", chrome);
        const string titleKey = "modpanel.sidebar.scope.title";
        const string titleFallback = "KitLib · Mod settings panel";
        const string bodyKey = "modpanel.sidebar.scope.body";
        const string bodyFallback =
            "When STS2-RitsuLib is enabled, this view layers Ritsu-registered settings onto the game's own mod list: the sidebar reflects manifest ids from the official scan, and the right pane shows pages whose ModId matches the selected entry, with known framework id aliases folded in. The stock mod UI may eventually absorb similar behavior; this stays a lightweight bridge outside RitsuLib core for stability. Use it mainly to troubleshoot and verify registration—it complements the official manager and is not a replacement for it.";
        const string expandKey = "modpanel.sidebar.scope.expand";
        const string expandFallback = "Show details";
        const string collapseKey = "modpanel.sidebar.scope.collapse";
        const string collapseFallback = "Hide details";
        const string collapsedSummaryKey = "modpanel.sidebar.scope.collapsedSummary";
        const string collapsedSummaryFallback = "Mod settings panel · click to expand";
        var root = new VBoxContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        root.AddThemeConstantOverride("separation", 0);
        wrap.AddChild(root);
        var expandedStack = new VBoxContainer {
            Name = "ModPanelScopeExpanded",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        expandedStack.AddThemeConstantOverride("separation", 8);
        root.AddChild(expandedStack);
        var headerRow = new HBoxContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        headerRow.AddThemeConstantOverride("separation", 6);
        expandedStack.AddChild(headerRow);
        var title = new Label {
            Text = I18N.T(titleKey, titleFallback),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        title.AddThemeFontSizeOverride("font_size", 13);
        title.AddThemeColorOverride("font_color", accent);
        KitLibLocaleFonts.ApplyControl(title);
        headerRow.AddChild(title);
        var collapseBtn = new Button {
            Name = "ModPanelScopeCollapse",
            FocusMode = Control.FocusModeEnum.All,
            MouseDefaultCursorShape = Control.CursorShape.Arrow,
            CustomMinimumSize = new Vector2(26, 26),
            Icon = MdiIcon.Minus.Texture(14, ModPanelUiPalette.RichTextMuted),
            TooltipText = I18N.T(collapseKey, collapseFallback),
        };
        ApplyScopeStripIconButton(collapseBtn);
        headerRow.AddChild(collapseBtn);
        var body = new Label {
            Text = I18N.T(bodyKey, bodyFallback),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        body.AddThemeFontSizeOverride("font_size", 11);
        body.AddThemeColorOverride("font_color", ModPanelUiPalette.RichTextBody);
        KitLibLocaleFonts.ApplyControl(body);
        expandedStack.AddChild(body);
        var collapsedBtn = new Button {
            Name = "ModPanelScopeCollapsed",
            FocusMode = Control.FocusModeEnum.All,
            MouseDefaultCursorShape = Control.CursorShape.Arrow,
            Flat = true,
            Text = I18N.T(collapsedSummaryKey, collapsedSummaryFallback),
            Icon = MdiIcon.ChevronRight.Texture(16, ModPanelUiPalette.RichTextMuted),
            IconAlignment = HorizontalAlignment.Left,
            Alignment = HorizontalAlignment.Left,
            TooltipText = I18N.T(expandKey, expandFallback),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 30),
        };
        collapsedBtn.AddThemeFontSizeOverride("font_size", 11);
        collapsedBtn.AddThemeColorOverride("font_color", ModPanelUiPalette.RichTextMuted);
        KitLibLocaleFonts.ApplyControl(collapsedBtn);
        ApplyCollapsedScopeStripButton(collapsedBtn);
        root.AddChild(collapsedBtn);
        void ApplyChromeT(float t) {
            ApplyScopeStripChromeMargins(chrome, accent, t);
            wrap.QueueRedraw();
        }
        void SyncUiInstant(bool isExpanded) {
            ApplyChromeT(isExpanded ? 1f : 0f);
            expandedStack.Visible = isExpanded;
            collapsedBtn.Visible = !isExpanded;
            expandedStack.Modulate = new Color(1f, 1f, 1f, isExpanded ? 1f : 0f);
            collapsedBtn.Modulate = new Color(1f, 1f, 1f, isExpanded ? 0f : 1f);
        }
        void Persist(bool isExpanded) {
            SettingsStore.Current.ModPanelScopeStripExpanded = isExpanded;
            SettingsStore.Save();
        }
        void KillScopeTween() {
            if (!wrap.HasMeta(ScopeStripTweenMeta))
                return;
            var v = wrap.GetMeta(ScopeStripTweenMeta);
            if (v.VariantType == Variant.Type.Object && v.AsGodotObject() is Tween oldTw)
                oldTw.Kill();
            wrap.RemoveMeta(ScopeStripTweenMeta);
        }
        void RunToggle(bool toExpanded) {
            if (toExpanded == expandedStack.Visible)
                return;
            KillScopeTween();
            if (!GodotObject.IsInstanceValid(wrap) || !wrap.IsInsideTree()) {
                SyncUiInstant(toExpanded);
                Persist(toExpanded);
                return;
            }
            if (toExpanded) {
                var tw = wrap.CreateTween();
                wrap.SetMeta(ScopeStripTweenMeta, tw);
                tw.SetParallel(true);
                tw.TweenProperty(collapsedBtn, "modulate:a", 0f, 0.15f)
                    .SetEase(Tween.EaseType.In)
                    .SetTrans(Tween.TransitionType.Sine);
                tw.TweenMethod(
                        Callable.From((double u) => ApplyChromeT((float)u)),
                        0.0,
                        1.0,
                        0.22f)
                    .SetEase(Tween.EaseType.Out)
                    .SetTrans(Tween.TransitionType.Cubic);
                tw.SetParallel(false);
                tw.TweenCallback(Callable.From(() => {
                    collapsedBtn.Visible = false;
                    collapsedBtn.Modulate = Colors.White;
                    expandedStack.Visible = true;
                    expandedStack.Modulate = new Color(1f, 1f, 1f, 0f);
                }));
                tw.TweenProperty(expandedStack, "modulate:a", 1f, 0.2f)
                    .SetEase(Tween.EaseType.Out)
                    .SetTrans(Tween.TransitionType.Cubic);
                tw.TweenCallback(Callable.From(() => {
                    Persist(true);
                    if (wrap.HasMeta(ScopeStripTweenMeta))
                        wrap.RemoveMeta(ScopeStripTweenMeta);
                }));
            }
            else {
                var tw = wrap.CreateTween();
                wrap.SetMeta(ScopeStripTweenMeta, tw);
                tw.SetParallel(true);
                tw.TweenProperty(expandedStack, "modulate:a", 0f, 0.18f)
                    .SetEase(Tween.EaseType.In)
                    .SetTrans(Tween.TransitionType.Sine);
                tw.TweenMethod(
                        Callable.From((double u) => ApplyChromeT((float)u)),
                        1.0,
                        0.0,
                        0.2f)
                    .SetEase(Tween.EaseType.Out)
                    .SetTrans(Tween.TransitionType.Cubic);
                tw.SetParallel(false);
                tw.TweenCallback(Callable.From(() => {
                    expandedStack.Visible = false;
                    expandedStack.Modulate = Colors.White;
                    collapsedBtn.Visible = true;
                    collapsedBtn.Modulate = new Color(1f, 1f, 1f, 0f);
                }));
                tw.TweenProperty(collapsedBtn, "modulate:a", 1f, 0.16f)
                    .SetEase(Tween.EaseType.Out)
                    .SetTrans(Tween.TransitionType.Cubic);
                tw.TweenCallback(Callable.From(() => {
                    Persist(false);
                    if (wrap.HasMeta(ScopeStripTweenMeta))
                        wrap.RemoveMeta(ScopeStripTweenMeta);
                }));
            }
        }
        collapseBtn.Pressed += () => RunToggle(false);
        collapsedBtn.Pressed += () => RunToggle(true);
        SyncUiInstant(SettingsStore.Current.ModPanelScopeStripExpanded);
        wrap.TreeExiting += KillScopeTween;
        return wrap;
    }
    private static void ApplyScopeStripChromeMargins(StyleBoxFlat chrome, Color accent, float expandedT) {
        var u = Mathf.Clamp(expandedT, 0f, 1f);
        chrome.ContentMarginLeft = Mathf.RoundToInt(Mathf.Lerp(8f, 12f, u));
        chrome.ContentMarginRight = Mathf.RoundToInt(Mathf.Lerp(8f, 12f, u));
        chrome.ContentMarginTop = Mathf.RoundToInt(Mathf.Lerp(5f, 10f, u));
        chrome.ContentMarginBottom = Mathf.RoundToInt(Mathf.Lerp(5f, 10f, u));
        var cr = Mathf.RoundToInt(Mathf.Lerp(5f, 9f, u));
        chrome.CornerRadiusTopLeft = cr;
        chrome.CornerRadiusTopRight = cr;
        chrome.CornerRadiusBottomRight = cr;
        chrome.CornerRadiusBottomLeft = cr;
        var ba = Mathf.Lerp(0.38f, 0.65f, u);
        chrome.BorderColor = new Color(accent.R, accent.G, accent.B, ba);
        chrome.BgColor = new Color(Mathf.Lerp(0.045f, 0.055f, u), Mathf.Lerp(0.042f, 0.052f, u), Mathf.Lerp(0.038f, 0.048f, u), 0.98f);
    }
    internal static void ApplyDetailTitleEditButton(Button btn) => ApplyScopeStripIconButton(btn);

    private static void ApplyScopeStripIconButton(Button btn) {
        btn.Flat = true;
        var normal = new StyleBoxFlat {
            BgColor = Colors.Transparent,
            ContentMarginLeft = 4,
            ContentMarginRight = 4,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        };
        var hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = new Color(1f, 1f, 1f, 0.06f);
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", hover);
        btn.AddThemeStyleboxOverride("focus", normal);
    }
    private static void ApplyCollapsedScopeStripButton(Button btn) {
        var normal = new StyleBoxFlat {
            BgColor = Colors.Transparent,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        };
        var hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = new Color(1f, 1f, 1f, 0.05f);
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", hover);
        btn.AddThemeStyleboxOverride("focus", normal);
    }
}
