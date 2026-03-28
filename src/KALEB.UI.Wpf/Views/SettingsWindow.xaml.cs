using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using KALEB.UI.Wpf.Abstractions;
using KALEB.UI.Wpf.ViewModels;
using NLog;

namespace KALEB.UI.Wpf;

public partial class SettingsWindow : Window
{
    private static readonly Logger uiLogger = LogManager.GetLogger("UiLogger");
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private readonly string _baseAppsettingsPath;
    private readonly string _userAppsettingsPath;
    private readonly IAppRestartService _restartService;
    private readonly SettingsEditorViewModel _vm;

    public SettingsWindow(string baseAppsettingsPath, string userAppsettingsPath, IAppRestartService restartService)
    {
        InitializeComponent();

        _baseAppsettingsPath = baseAppsettingsPath ?? throw new ArgumentNullException(nameof(baseAppsettingsPath));
        _userAppsettingsPath = userAppsettingsPath ?? throw new ArgumentNullException(nameof(userAppsettingsPath));
        _restartService = restartService ?? throw new ArgumentNullException(nameof(restartService));

        if (!File.Exists(_userAppsettingsPath))
        {
            uiLogger.Warn($"appsettings.user.json not found: {_userAppsettingsPath}. Continue with default settings.");
        }

        if (!File.Exists(_userAppsettingsPath) && !File.Exists(_baseAppsettingsPath))
        {
            throw new FileNotFoundException("appsettings.json user and default not found", _baseAppsettingsPath);
        }

        _vm = new SettingsEditorViewModel();
        _vm.Load(_baseAppsettingsPath, _userAppsettingsPath);
        DataContext = _vm;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_vm.IsDirty)
        {
            return; // einfach schließen
        }

        var res = MessageBox.Show(
            this,
            "Änderungen speichern und Anwendung neu starten?",
            "Settings geändert",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Cancel)
        {
            e.Cancel = true;
            return;
        }

        if (res == MessageBoxResult.No)
        {
            // Verwerfen, einfach schließen
            return;
        }

        if (res == MessageBoxResult.Yes)
        {
            try
            {
                MessageBox.Show(this, $"Save settings to:\n{_userAppsettingsPath}", "Debug: Settings-Path",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                _vm.SaveUserOverride(_userAppsettingsPath);
                _restartService.Restart();
            }
            catch (Exception ex)
            {
                e.Cancel = true;
                MessageBox.Show(this,
                    $"Speichern der Einstellungen ist fehlgeschlagen:\n{ex.Message}",
                    "Fehler beim Speichern",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}
