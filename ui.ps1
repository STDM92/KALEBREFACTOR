# wire-di-wpf.ps1
$proj = "src/KALEB.UI.Wpf/KALEB.UI.Wpf.csproj"
$root = "src/KALEB.UI.Wpf"

# 1) Packages
dotnet add $proj package Microsoft.Extensions.Hosting
dotnet add $proj package Microsoft.Extensions.Configuration.Json
dotnet add $proj package Microsoft.Extensions.Logging

# 2) Backup originals (once)
mkdir "$root/_backup" -ErrorAction SilentlyContinue | Out-Null
foreach ($f in @("App.xaml","App.xaml.cs","MainWindow.xaml","MainWindow.xaml.cs")) {
  if (Test-Path "$root/$f" -and -not (Test-Path "$root/_backup/$f")) {
    Copy-Item "$root/$f" "$root/_backup/$f"
  }
}

# 3) App.xaml
@'
<Application x:Class="KALEB.UI.Wpf.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             ShutdownMode="OnMainWindowClose">
    <Application.Resources/>
</Application>
'@ | Set-Content "$root/App.xaml" -Encoding UTF8

# 4) App.xaml.cs
@'
using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace KALEB.UI.Wpf
{
    public partial class App : Application
    {
        private IHost? _host;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((ctx, services) =>
                {
                    // ViewModels
                    services.AddSingleton<ViewModels.MainViewModel>();

                    // Services
                    services.AddSingleton<Services.ITimeService, Services.TimeService>();

                    // Windows
                    services.AddTransient<MainWindow>();
                })
                .Build();

            var main = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = main;
            main.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _host?.Dispose();
            base.OnExit(e);
        }
    }
}
'@ | Set-Content "$root/App.xaml.cs" -Encoding UTF8

# 5) MainWindow.xaml
@'
<Window x:Class="KALEB.UI.Wpf.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="KALEB — Hello DI" Height="220" Width="420">
    <Grid Margin="16">
        <StackPanel>
            <TextBlock Text="KALEB UI is alive 🎉" FontSize="20" FontWeight="Bold" Margin="0,0,0,8"/>
            <TextBlock Text="Timestamp from DI service:" FontWeight="SemiBold"/>
            <TextBlock Text="{Binding Now}" FontFamily="Consolas" FontSize="14" Margin="0,2,0,12"/>
            <Button Content="Refresh time" Width="140" Padding="8" Command="{Binding RefreshCommand}"/>
        </StackPanel>
    </Grid>
</Window>
'@ | Set-Content "$root/MainWindow.xaml" -Encoding UTF8

# 6) MainWindow.xaml.cs
@'
using System.Windows;

namespace KALEB.UI.Wpf
{
    public partial class MainWindow : Window
    {
        public MainWindow(ViewModels.MainViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
        }
    }
}
'@ | Set-Content "$root/MainWindow.xaml.cs" -Encoding UTF8

# 7) ViewModel
mkdir "$root/ViewModels" -ErrorAction SilentlyContinue | Out-Null
@'
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using KALEB.UI.Wpf.Services;

namespace KALEB.UI.Wpf.ViewModels
{
    public sealed class MainViewModel : INotifyPropertyChanged
    {
        private readonly ITimeService _time;
        private string _now;

        public MainViewModel(ITimeService time)
        {
            _time = time;
            _now = _time.NowString();
            RefreshCommand = new RelayCommand(_ => Now = _time.NowString());
        }

        public string Now
        {
            get => _now;
            private set { _now = value; OnPropertyChanged(); }
        }

        public ICommand RefreshCommand { get; }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // Tiny inline command (kept local for simplicity)
    public sealed class RelayCommand : ICommand
    {
        private readonly Action<object?> _exec;
        private readonly Func<object?, bool>? _can;

        public RelayCommand(Action<object?> exec, Func<object?, bool>? can = null)
        { _exec = exec; _can = can; }

        public bool CanExecute(object? parameter) => _can?.Invoke(parameter) ?? true;
        public void Execute(object? parameter) => _exec(parameter);
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }
}
'@ | Set-Content "$root/ViewModels/MainViewModel.cs" -Encoding UTF8

# 8) Service
mkdir "$root/Services" -ErrorAction SilentlyContinue | Out-Null
@'
using System;

namespace KALEB.UI.Wpf.Services
{
    public interface ITimeService
    {
        string NowString();
    }

    public sealed class TimeService : ITimeService
    {
        public string NowString() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
    }
}
'@ | Set-Content "$root/Services/TimeService.cs" -Encoding UTF8

Write-Host "`n✅ DI + Host wired. Try: dotnet build && dotnet run --project $proj"
