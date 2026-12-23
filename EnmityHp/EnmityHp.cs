using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.DalamudServices;
using ECommons.DalamudServices.Legacy;
using ECommons.Funding;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text;
using System;
using System.Globalization;
using System.Linq;

namespace EnmityHp
{
    unsafe class EnmityHp : IDalamudPlugin
    {
        private const string EnemyList = "_EnemyList";
        private const int MinHpFontSize = 6;
        private const int MaxHpFontSize = 21;
        private const int NativeNameFontSize = 12;
        private static readonly string[] HpPrecisionExamples = ["85%", "85.4%", "85.43%", "85.432%"];
        private static readonly string[] HpFonts =
            ["Match enemy name", "Axis", "Miedinger Medium", "Miedinger", "Trump Gothic", "Jupiter", "Jupiter Large"];
        private static readonly string[] HpFontSizes =
            ["Match enemy name", .. Enumerable.Range(MinHpFontSize, MaxHpFontSize - MinHpFontSize + 1).Select(size => $"{size} pt")];
        private readonly Config config;
        private readonly SeStringBuilder text = new();
        private readonly HpTextNode[] hpNodes = new HpTextNode[AddonEnemyList.MaxEnemyCount];
        private bool configOpen;
        private int modifiedRows;
        private int ellipsisRows;

        public string Name => "EnemyListHP";

        public EnmityHp(IDalamudPluginInterface pluginInterface)
        {
            ECommonsMain.Init(pluginInterface, this);
            config = Svc.PluginInterface.GetPluginConfig() as Config ?? new Config();
            config.DecimalPlaces = Math.Clamp(config.DecimalPlaces, 0, HpPrecisionExamples.Length - 1);
            config.HpFont = Math.Clamp(config.HpFont, 0, HpFonts.Length - 1);
            config.NameGap = Math.Clamp(config.NameGap, 0, Config.MaxNameGap);
            // Previous configs stored 50–175 as a percentage of the 12 pt name.
            if (config.HpFontSize is >= 50 and <= 175)
                config.HpFontSize = config.HpFontSize == 100 ? 0 : (NativeNameFontSize * config.HpFontSize + 50) / 100;
            if (config.HpFontSize != 0)
                config.HpFontSize = Math.Clamp(config.HpFontSize, MinHpFontSize, MaxHpFontSize);
            Svc.PluginInterface.UiBuilder.Draw += DrawConfig;
            Svc.PluginInterface.UiBuilder.OpenConfigUi += OpenConfig;
            Svc.PluginInterface.UiBuilder.OpenMainUi += OpenConfig;
            Svc.Framework.Update += OnFrameworkUpdate;
            Svc.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, EnemyList, OnEnemyListBeforeRefresh);
            Svc.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, EnemyList, OnEnemyListRefresh);
            Svc.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, EnemyList, OnEnemyListFinalize);
            PatreonBanner.IsOfficialPlugin = () => true;
        }

        public void Dispose()
        {
            Svc.PluginInterface.UiBuilder.Draw -= DrawConfig;
            Svc.PluginInterface.UiBuilder.OpenConfigUi -= OpenConfig;
            Svc.PluginInterface.UiBuilder.OpenMainUi -= OpenConfig;
            Svc.Framework.Update -= OnFrameworkUpdate;
            Svc.AddonLifecycle.UnregisterListener(OnEnemyListBeforeRefresh, OnEnemyListRefresh);
            _ = Svc.Framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    if (modifiedRows != 0)
                        UpdateEnemyNames((AddonEnemyList*)Svc.GameGui.GetAddonByName(EnemyList, 1).Address, false);
                    ReleaseHpNodes();
                }
                finally
                {
                    Svc.AddonLifecycle.UnregisterListener(OnEnemyListFinalize);
                }
            });
        }

        private void OpenConfig() => configOpen = true;

        private void DrawConfig()
        {
            if (!configOpen) return;

            if (ImGui.Begin("EnemyListHP configuration", ref configOpen, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.SetNextItemWidth(165f);
                ImGui.Combo("HP decimal places", ref config.DecimalPlaces, HpPrecisionExamples, HpPrecisionExamples.Length);
                ImGui.SetNextItemWidth(165f);
                ImGui.Combo("HP font", ref config.HpFont, HpFonts, HpFonts.Length);
                ImGui.SetNextItemWidth(165f);
                var fontSizeIndex = config.HpFontSize == 0 ? 0 : config.HpFontSize - MinHpFontSize + 1;
                if (ImGui.Combo("HP font size", ref fontSizeIndex, HpFontSizes, HpFontSizes.Length))
                    config.HpFontSize = fontSizeIndex == 0 ? 0 : MinHpFontSize + fontSizeIndex - 1;
                ImGui.SetNextItemWidth(165f);
                ImGui.SliderInt("Name gap", ref config.NameGap, 0, Config.MaxNameGap, "%d px", ImGuiSliderFlags.AlwaysClamp);
                Util.NullColorEdit(ref config.Color, "Customize HP text color", ImGuiCol.Text);
                ImGui.NewLine();
                Util.ImGuiLineCentered("donate", PatreonBanner.DrawRaw);
            }
            ImGui.End();

            if (!configOpen)
            {
                Svc.PluginInterface.SavePluginConfig(config);
                Svc.PluginInterface.UiBuilder.AddNotification("EnemyListHP", "Configuration saved", NotificationType.Success);
            }
        }

        private void OnFrameworkUpdate(IFramework framework)
        {
            var showHp = Svc.Condition[ConditionFlag.InCombat] && !Svc.ClientState.IsPvP;
            if (showHp || modifiedRows != 0)
                UpdateEnemyNames((AddonEnemyList*)Svc.GameGui.GetAddonByName(EnemyList, 1).Address, showHp);
        }

        private void OnEnemyListRefresh(AddonEvent type, AddonArgs args)
        {
            // The game rewrites the names when it processes the enemy-list arrays.
            UpdateEnemyNames((AddonEnemyList*)args.Addon.Address,
                Svc.Condition[ConditionFlag.InCombat] && !Svc.ClientState.IsPvP);
        }

        private void OnEnemyListBeforeRefresh(AddonEvent type, AddonArgs args)
        {
            // The game can reposition the cast bar during its update.
            foreach (var node in hpNodes)
                node?.SetCastOffset(0f);
        }

        private void OnEnemyListFinalize(AddonEvent type, AddonArgs args)
        {
            ReleaseHpNodes();
            modifiedRows = 0;
            ellipsisRows = 0;
        }

        private void ReleaseHpNodes()
        {
            foreach (var node in hpNodes)
                node?.Dispose();
            Array.Clear(hpNodes);
        }

        private void UpdateEnemyNames(AddonEnemyList* addon, bool showHp)
        {
            if (addon == null || addon->UldManager.NodeListCount < 12) return;

            showHp &= addon->IsVisible;
            if (!showHp && modifiedRows == 0) return;

            var names = EnemyListStringArray.Instance();
            var enemies = showHp ? EnemyListNumberArray.Instance() : null;
            var count = enemies == null ? 0 : Math.Min(enemies->EnemyCount, addon->EnemyCount);
            var font = config.HpFont;
            var fontSize = config.HpFontSize;
            var gap = config.NameGap;
            Span<char> format = stackalloc char[] { 'F', (char)('0' + config.DecimalPlaces) };
            Span<char> percent = stackalloc char[12];
            percent[0] = ' ';

            // Each row stores its button, container, and name node in that order.
            var rows = &addon->EnemyOneComponent;
            for (int i = 0; i < AddonEnemyList.MaxEnemyCount; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                var name = (AtkTextNode*)row[2];
                if (name == null || name->AtkResNode.Type != NodeType.Text) continue;

                var original = names == null ? default : names->Members[i].EnemyName;
                var originalText = original.AsSpan();
                var rowBit = 1 << i;
                double hp = -1;
                var isCasting = false;
                if (i < count && !originalText.IsEmpty)
                {
                    ref var enemy = ref enemies->Enemies[i];
                    hp = enemy.RemainingHPPercent;
                    isCasting = enemy.CastPercent >= 0;
                    if (Svc.Objects.SearchByEntityId((uint)enemy.EntityId) is IBattleChara { MaxHp: > 0 } battleChara)
                        hp = 100.0 * battleChara.CurrentHp / battleChara.MaxHp;
                }
                if (hp < 0)
                {
                    hpNodes[i]?.Hide();
                    if ((modifiedRows & rowBit) == 0) continue;

                    if ((ellipsisRows & rowBit) != 0)
                        name->TextFlags |= TextFlags.Ellipsis;
                    if (originalText.IsEmpty)
                        name->SetText(string.Empty);
                    else
                        name->SetText(original);
                    modifiedRows &= ~rowBit;
                    ellipsisRows &= ~rowBit;
                    continue;
                }

                if (!hp.TryFormat(percent[1..^1], out var length, format, CultureInfo.InvariantCulture))
                    continue;
                percent[length + 1] = '%';

                // Allow the name and suffix to extend beyond the native text width.
                if ((name->TextFlags & TextFlags.Ellipsis) != 0)
                    ellipsisRows |= rowBit;
                name->TextFlags &= ~TextFlags.Ellipsis;
                var color = config.Color;
                hpNodes[i] ??= HpTextNode.Create(row[0], name);

                if (hpNodes[i] is { } hpNode)
                {
                    if (!name->NodeText.AsSpan().SequenceEqual(originalText))
                        name->SetText(original);
                    var hpFont = font == 0 ? name->FontType : (FontType)(font - 1);
                    var size = fontSize == 0 ? name->FontSize : (byte)fontSize;
                    hpNode.Show(name, text.Clear().Append(percent[1..(length + 2)]).GetViewAsSpan(), hpFont, size, color, gap, isCasting);
                }
                else
                {
                    text.Clear().Append(originalText);
                    if (color.HasValue)
                        text.PushColorRgba(color.Value);
                    text.Append(percent[..(length + 2)]);
                    if (color.HasValue)
                        text.PopColor();
                    var updated = text.GetViewAsSpan();
                    if (!name->NodeText.AsSpan().SequenceEqual(updated))
                        name->SetText(updated);
                }
                modifiedRows |= rowBit;
            }
        }
    }
}
