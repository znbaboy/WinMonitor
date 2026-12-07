using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;

namespace WinMonitor.UI
{
    /// <summary>
    /// Mica Alt behind the panel. The panel never takes focus, and Windows draws Mica as a flat colour
    /// on windows that are not active, so this backdrop always reports itself active.
    /// </summary>
    internal sealed class MicaAltBackdrop : Microsoft.UI.Xaml.Media.SystemBackdrop
    {
        private MicaController? _controller;
        private readonly SystemBackdropConfiguration _config = new() { IsInputActive = true };

        public void SetDark(bool dark) => _config.Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(target, xamlRoot);
            _controller = new MicaController { Kind = MicaKind.BaseAlt };
            _controller.SetSystemBackdropConfiguration(_config);
            _controller.AddSystemBackdropTarget(target);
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
