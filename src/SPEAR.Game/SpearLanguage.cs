#nullable enable
using DynamicEwMod.UI;
using SeaPower;
using SPEAR.Ai.Doctrine;
using SPEAR.Core;

namespace SPEAR.Game
{
    // Follow the game even when the EW module is disabled.
    public sealed partial class SpearPlugin
    {
        private LanguageResourceHandler? _resources;
        private bool _pending;
        private bool _initialRefreshQueued;

        private static string? InitialLanguage()
        {
            // The resource handler starts in English before the game loads user settings.
            if (Singleton<LanguageResourceHandler>.InstanceExists())
            {
                var handler = Singleton<LanguageResourceHandler>.Instance;
                if (handler.LanguageDictionary != null) return handler.Language;
            }
            return Singleton<OptionsManager>.InstanceExists()
                ? Singleton<OptionsManager>.Instance.OptionsIni?.readValue("General", "Language", "")
                : null;
        }

        private void OnLanguageChanged(object? sender, System.EventArgs args) => _pending = true;

        private void UpdateLanguage()
        {
            if (_resources == null && Singleton<LanguageResourceHandler>.InstanceExists())
            {
                _resources = Singleton<LanguageResourceHandler>.Instance;
                _resources.LanguageChanged += OnLanguageChanged;
                _pending = true;
                _initialRefreshQueued = false;
            }
            // The game assigns the dictionary wrapper during initLanguages. An empty
            // locale store can still be initialized and use the English fallback.
            if (!_initialRefreshQueued && _resources != null && _resources.LanguageDictionary != null)
            {
                _initialRefreshQueued = true;
                _pending = true;
            }

            // Only touch Noesis on the next safe frame, outside the native event callback.
            if (_pending && !NoesisTeardown.InProgress)
            {
                _pending = false;
                bool changed = UiLocale.SelectLanguage(InitialLanguage());
                if (changed)
                {
                    SpearDoctrineDropdownItem.RefreshLocalizedDisplay();
                    if (DynamicEwMod.EwPlugin.IsActive) EwDrawerShell.RefreshLanguage();
                }
            }
        }
    }
}
