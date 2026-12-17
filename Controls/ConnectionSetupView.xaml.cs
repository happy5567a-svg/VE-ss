using System.ComponentModel;
using GTScan.Models;
using GTScan.Services;
using GTScan.ViewModels;

namespace GTScan.Controls;

/// <summary>
/// The connection setup steps. Bound to <see cref="MainViewModel"/> (inherited BindingContext).
/// The radio groups are single-select and handled here: the tap sets the view model, and every
/// button is re-ticked from the view model (same as GT Scan's main page).
/// </summary>
public partial class ConnectionSetupView : ContentView
{
    private MainViewModel? _vm;
    private bool _syncingRadios;

    public ConnectionSetupView()
    {
        InitializeComponent();
        ApplyAdvanced();
    }

    /// <summary>
    /// Bus protocol, ECU address/filter and the DVI link show only with Settings → Advanced connection
    /// options on. The module scan after connecting covers both buses, so most people never need them.
    /// </summary>
    public void ApplyAdvanced()
    {
        bool on = AppSettings.AdvancedConnection;
        ProtoPanel.IsVisible = on;
        EcuWrap.IsVisible = on;
        DviPanel.IsVisible = on;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.Devices.CollectionChanged -= OnDevicesChanged;
        }
        _vm = BindingContext as MainViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmChanged;
            _vm.Devices.CollectionChanged += OnDevicesChanged;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100), SyncRadios);
        }
    }

    // Found scan tools arrive as new radio rows; tick the selected one once they exist.
    private void OnDevicesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100), SyncRadios);

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SelectedConnection) or nameof(MainViewModel.SelectedProtocol)
            or nameof(MainViewModel.SelectedDevice) or nameof(MainViewModel.IsConnected))
            MainThread.BeginInvokeOnMainThread(SyncRadios);
    }

    private void OnRadioCheckedChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (_vm is null || _syncingRadios || !e.Value || sender is not RadioButton rb) return;
        switch (rb.GroupName)
        {
            case "Conn" when rb.Value is ConnectionKind kind: _vm.SelectedConnection = kind; break;
            case "Proto" when rb.Value is ObdProtocol protocol: _vm.SelectedProtocol = protocol; break;
            case "Device" when rb.Value is ScanDevice device: _vm.SelectedDevice = device; break;
        }
        SyncRadios();
    }

    public void SyncRadios()
    {
        if (_vm is null) return;
        _syncingRadios = true;
        try
        {
            SyncGroup(ConnGroup, v => v is ConnectionKind k && k == _vm.SelectedConnection);
            SyncGroup(ProtoGroup, v => v is ObdProtocol p && p == _vm.SelectedProtocol);
            SyncGroup(DeviceGroup, v => v is ScanDevice d && d.Equals(_vm.SelectedDevice));
        }
        finally
        {
            _syncingRadios = false;
        }
    }

    private static void SyncGroup(Layout group, Func<object?, bool> isSelected)
    {
        foreach (var rb in group.GetVisualTreeDescendants().OfType<RadioButton>())
        {
            bool on = isSelected(rb.Value);
            if (rb.IsChecked != on) rb.IsChecked = on;
        }
    }
}
