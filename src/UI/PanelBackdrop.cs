using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;

namespace WinMonitor.UI
{
    /// <summary>
    /// The panel's backdrop: Acrylic (like Quick Settings, blurs what is behind) or Mica Alt (wallpaper tint).
    /// The panel never takes focus, and Windows draws both as a flat colour on inactive windows,
    /// so this backdrop always reports itself active.
    /// </summary>
    internal sealed class PanelBackdrop : Microsoft.UI.Xaml.Media.SystemBackdrop
    {
        private readonly bool _acrylic;
        private ISystemBackdropControllerWithTargets? _controller;
        private readonly SystemBackdropConfiguration _config = new() { IsInputActive = true };

        public PanelBackdrop(bool acrylic) => _acrylic = acrylic;
        public bool IsAcrylic => _acrylic;

        public static bool Supported(bool acrylic) => acrylic ? DesktopAcrylicController.IsSupported() : MicaController.IsSupported();

        public void SetDark(bool dark) => _config.Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(target, xamlRoot);
            if (_acrylic)
            {
                var c = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Base };
                c.SetSystemBackdropConfiguration(_config);
                c.AddSystemBackdropTarget(target);
                _controller = c;
            }
            else
            {
                var c = new MicaController { Kind = MicaKind.BaseAlt };
                c.SetSystemBackdropConfiguration(_config);
                c.AddSystemBackdropTarget(target);
                _controller = c;
            }
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            if (_controller != null)
            {
                _controller.RemoveSystemBackdropTarget(target);
                _controller.Dispose();
                _controller = null;
            }
            base.OnTargetDisconnected(target);
        }
    }
}
