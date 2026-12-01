using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Commands;
using MikiRhino.Plugin.Host;
using Rhino;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private BridgeSkillMetadata[] SkillMetadata() => _skills.Skills.Select(skill => new BridgeSkillMetadata(
        skill.Id, skill.SlashCommand, skill.Name, string.IsNullOrEmpty(skill.NameZh) ? skill.Name : skill.NameZh,
        skill.Description, string.IsNullOrEmpty(skill.DescriptionZh) ? skill.Description : skill.DescriptionZh,
        skill.Scope.ToString(), skill.Category, _skills.IsEnabled(skill.Id), skill.AlwaysOn)).ToArray();

    private async Task SetSkillEnabledAsync(SetSkillEnabledRequest request)
    {
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = await UiThread.Run(() =>
            {
                RequireIdle();
                var skill = _skills.GetById(request.SkillId) ?? throw PluginI18n.Error("panel.skillUnavailable", _settings.Locale);
                if (skill.AlwaysOn && !request.Enabled) throw PluginI18n.Error("panel.skillPinned", _settings.Locale);
                var disabled = _settings.DisabledSkillIds.ToHashSet(StringComparer.Ordinal);
                if (request.Enabled) disabled.Remove(skill.Id); else disabled.Add(skill.Id);
                // Retire the native server's frozen catalog before changing access preferences.
                // A later manual start reloads both the packs and the persisted enabled set.
                NativeMcpServer.Stop();
                return _settings with { DisabledSkillIds = disabled.ToArray() };
            }).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() =>
            {
                // A manual MCP start may have raced the asynchronous save and loaded the old policy.
                NativeMcpServer.Stop();
                _settings = settings;
                _undo.Invalidate(); ResetModelingContext();
                ReloadSkills(RhinoDoc.ActiveDoc);
                _diff.Clear(); Emit(new DiffUpdatedEvent([], [], []));
                Emit(new SkillsUpdatedEvent(SkillMetadata()));
            }).ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }
}
