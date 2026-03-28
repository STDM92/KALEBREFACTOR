using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

using KALEB.CameraSim.Abstractions;
using KALEB.Contracts;
using KALEB.RobotController;
using KALEB.UI.Wpf.Abstractions;
using KALEB.Workspace;

using Microsoft.Extensions.Options;

using NLog;

// KALEB namespaces


namespace KALEB.UI.Wpf;

public partial class MainWindow : Window
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
    private byte[]? _workspacePng;
    private Image? _workspaceImage;
    private readonly IAppRestartService _restartService;
    private BitmapSource? _workspaceBitmap;
    private int _workspacePngHash;

    #region Ctro & lifecylce

    private static async Task<bool> WaitUntilExistsAsync(string path, TimeSpan timeout)
    {
        var stop = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < stop)
        {
            if (File.Exists(path))
            {
                return true;
            }

            await Task.Delay(50);
        }

        return File.Exists(path);
    }

    #endregion


    // ===== Window chrome buttons =====
    private void OnMinimize(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestore(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Close();
    }

    // Allow dragging the window by the top bar background
    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Double-click to maximize/restore
        if (e.ClickCount == 2)
        {
            OnMaximizeRestore(sender, e);
            return;
        }

        // Drag move
        try
        {
            DragMove();
        }
        catch
        {
            /* ignore if drag not allowed */
        }
    }

    // ===== View controls =====
    private void SldCell_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!UiReady)
        {
            return;
        }

        Render();
    }

    private void SldZoom_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || ZoomTransform is not ScaleTransform st)
        {
            return; // ignore until loaded
        }

        var z = Math.Max(0.1, e.NewValue);
        st.ScaleX = z;
        st.ScaleY = z;
    }

    #region Fields

    private const string SnapshotFileName = "snapshot.json";
    private const string CameraRunsRootDirectory = @"C:\Users\jakope\RiderProjects\KALEB\KALEB\CameraRuns";

    private readonly Dictionary<GridCellState, Brush> _palette = new()
    {
        { GridCellState.Empty, Brushes.LightGray },
        { GridCellState.StackAvailable, Brushes.DarkGreen },
        { GridCellState.Blocked, Brushes.DarkRed },
        { GridCellState.Wall, Brushes.SlateGray }
    };

    private ICameraSimSession? _camera;
    private bool _firstTriggered;
    private PointI2? _goalCell;

    private bool _goalLocked;

    // UI state
    private PointI2? _PickedCell;
    private (int col, int row)? _framedUiCell;
    private string? _runDirectory;

    private bool UiReady => IsLoaded && CanvasGrid != null;

    private PointI2? _lastPickedCell; // from plan.PickedCell
    private IReadOnlyList<(double X1mm, double Y1mm, double X2mm, double Y2mm)>? _planArrowsMm;
    private IReadOnlyList<TcpPose>? _tcpPoses;


    public sealed class GoalCellEventArgs : EventArgs
    {
        public GoalCellEventArgs(int x, int y, bool locked)
        {
            X = x;
            Y = y;
            Locked = locked;
        }

        public int X { get; }
        public int Y { get; }
        public bool Locked { get; }
    }


    public event EventHandler? LoadWorkspaceRequested;
    public event EventHandler? ManualUnloadRequested;
    public event EventHandler? AutoUnloadRequested;
    public event EventHandler? StopRequested;
    public event EventHandler? HomingRequested;
    public event EventHandler? ConnectRequested;
    public event EventHandler? DisconnectRequested;
    public event EventHandler? WizardRequested;
    public event EventHandler<GoalCellEventArgs>? ChuteCellLocked;


    // --- State ---
    private WorkspaceModel? _ws;

    private readonly double _wallThicknessMm;
    private readonly ChuteOptions _chuteOptions;

    public MainWindow(MainViewModel vm,
        IOptions<WallOptions> wallOptions,
        IOptions<ChuteOptions> chuteOptions,
        IAppRestartService restartService)
    {
        InitializeComponent();

        _restartService = restartService ?? throw new ArgumentNullException(nameof(restartService));

        Thread.CurrentThread.CurrentCulture = CultureInfo.CurrentCulture;
        Thread.CurrentThread.CurrentUICulture = CultureInfo.CurrentCulture;
        DataContext = vm;
        _wallThicknessMm = wallOptions.Value.ThicknessMm;
        _chuteOptions = chuteOptions.Value;

        Loaded += (_, __) =>
        {
            Render();
        };
        UpdateStatus("UI Loaded Successfully. Click 'Start' to start the Process");
    }

    #endregion


    #region Orchestrators

    private void BtnLoadWorkspace_Click(object sender, RoutedEventArgs e)
    {
        LoadWorkspaceRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnManualUnload_Click(object sender, RoutedEventArgs e)
    {
        ManualUnloadRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        StopRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnAutoUnload_Click(object sender, RoutedEventArgs e)
    {
        AutoUnloadRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnHome_Click(object sender, RoutedEventArgs e)
    {
        HomingRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnConnect_Click(object sender, RoutedEventArgs e)
    {
        ConnectRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnDisconnect_Click(object sender, RoutedEventArgs e)
    {
        DisconnectRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void BtnWizard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new WizardWindow(GetCurrentBasePose) { Owner = this };
            var ok = dlg.ShowDialog();
            if (ok == true && dlg.Result is not null)
            {
                // Your fixed Slip reference points
                var S0 = (0.000, 0.000, 10.00);
                var S1 = (0.000, 500.00, 10.00);
                var S2 = (300.00, 500.00, 10.00);

                var (B0, B1, B2) = dlg.Result.Value;

                var (M, pretty) = BuildSlipToBaseFromThreePoints(
                    S0, S1, S2,
                    (B0.X, B0.Y, B0.Z),
                    (B1.X, B1.Y, B1.Z),
                    (B2.X, B2.Y, B2.Z)
                );


                // Write into appsettings.json
                var appSettingsPath =System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "KALEB",
                    "appsettings.user.json");
                UpdateSlipToBaseInAppSettings(appSettingsPath, M);

                UpdateStatus("Wizard: transform computed and saved to appsettings.json.\n" + pretty);

            }
            else
            {
                UpdateStatus("Wizard canceled.");
            }
        }
        catch (Exception ex)
        {
            UpdateStatus($"Wizard failed: {ex.Message}");
        }
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var basePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Configs", "appsettings.json");
            var userPath = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "KALEB",
                "appsettings.user.json");
            //var appSettingsPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Configs", "appsettings.json");

            var dlg = new SettingsWindow(basePath, userPath, _restartService)
            {
                Owner = this
            };

            dlg.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Settings konnten nicht geöffnet werden:\n{ex.Message}", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }


    private static (double[] M, string Pretty) BuildSlipToBaseFromThreePoints(
        (double x, double y, double z) S0, (double x, double y, double z) S1, (double x, double y, double z) S2,
        (double x, double y, double z) B0, (double x, double y, double z) B1, (double x, double y, double z) B2)
    {
        // --- local vec helpers ---
        static double Clean(double v, double eps = 1e-12)
        {
            return Math.Abs(v) < eps ? 0.0 : v;
        }

        static (double x, double y, double z) Sub((double x, double y, double z) a, (double x, double y, double z) b)
        {
            return (a.x - b.x, a.y - b.y, a.z - b.z);
        }

        static double Dot((double x, double y, double z) a, (double x, double y, double z) b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        static (double x, double y, double z) Cross((double x, double y, double z) a, (double x, double y, double z) b)
        {
            return (a.z * b.y - a.y * b.z, a.x * b.z - a.z * b.x, a.y * b.x - a.x * b.y);
        }

        static (double x, double y, double z) Mul((double x, double y, double z) a, double k)
        {
            return (a.x * k, a.y * k, a.z * k);
        }

        static (double x, double y, double z) Add((double x, double y, double z) a, (double x, double y, double z) b)
        {
            return (a.x + b.x, a.y + b.y, a.z + b.z);
        }

        static (double x, double y, double z) Norm((double x, double y, double z) v)
        {
            var n = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            if (n < 1e-12)
            {
                throw new InvalidOperationException("Degenerate points: cannot normalize.");
            }

            return (v.x / n, v.y / n, v.z / n);
        }

        // --- build orthonormal bases for Slip and Base from 3 points each ---
        // X axis along S0->S1, Y axis from the component of S0->S2 orth to X, Z = X×Y
        var xS = Norm(Sub(S1, S0));
        var tS = Sub(S2, S0);
        var yS = Norm(Sub(tS, Mul(xS, Dot(tS, xS))));
        var zS = Cross(xS, yS);

        var xB = Norm(Sub(B1, B0));
        var tB = Sub(B2, B0);
        var yB = Norm(Sub(tB, Mul(xB, Dot(tB, xB))));
        var zB = Cross(xB, yB);

        // Rotation that maps Slip basis to Base basis: R = [xB yB zB] * [xS yS zS]^T
        static double[,] MatFromCols((double x, double y, double z) c0, (double x, double y, double z) c1,
            (double x, double y, double z) c2)
        {
            return new[,] { { c0.x, c1.x, c2.x }, { c0.y, c1.y, c2.y }, { c0.z, c1.z, c2.z } };
        }

        var Bs = MatFromCols(xB, yB, zB);
        var Ss = MatFromCols(xS, yS, zS); // columns = slip basis

        static double[,] Trans(double[,] A)
        {
            return new[,]
                { { A[0, 0], A[1, 0], A[2, 0] }, { A[0, 1], A[1, 1], A[2, 1] }, { A[0, 2], A[1, 2], A[2, 2] } };
        }

        static double[,] Mul33(double[,] A, double[,] B)
        {
            var C = new double[3, 3];
            for (var r = 0; r < 3; r++)
            for (var c = 0; c < 3; c++)
            {
                C[r, c] = A[r, 0] * B[0, c] + A[r, 1] * B[1, c] + A[r, 2] * B[2, c];
            }

            return C;
        }

        var R = Mul33(Bs, Trans(Ss));

        // t = B0 - R * S0
        var RS0 = (
            R[0, 0] * S0.x + R[0, 1] * S0.y + R[0, 2] * S0.z,
            R[1, 0] * S0.x + R[1, 1] * S0.y + R[1, 2] * S0.z,
            R[2, 0] * S0.x + R[2, 1] * S0.y + R[2, 2] * S0.z
        );
        var t = Sub(B0, RS0);


        for (var r = 0; r < 3; r++)
        for (var c = 0; c < 3; c++)
        {
            R[r, c] = Clean(R[r, c]);
        }


        var M = new[]
        {
            R[0, 0], R[0, 1], R[0, 2],
            R[1, 0], R[1, 1], R[1, 2],
            R[2, 0], R[2, 1], R[2, 2],
            t.x, t.y, t.z
        };

        var pretty = $"[{string.Join(", ", M.Select(v => v.ToString("0.########")))}]";
        return (M, pretty);
    }

    private static void UpdateSlipToBaseInAppSettings(string appSettingsPath, double[] m12)
    {
        // Requires <PackageReference Include="System.Text.Json" Version="8.*" />
        var json = File.ReadAllText(appSettingsPath);
        var root = JsonNode.Parse(json) ?? new JsonObject();

        var frames = root["Frames"] as JsonObject
                     ?? (JsonObject)(root["Frames"] = new JsonObject());

        frames["SlipToBase"] = new JsonArray(m12.Select(v => (JsonNode)v).ToArray());

        File.WriteAllText(appSettingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }


    public async Task RenderWorkspaceAsync(WorkspaceModel ws)
    {
        if (!Dispatcher.CheckAccess())
        {
            await Dispatcher.InvokeAsync(() => { _ws = ws; Render(); UpdateStatus("Select first cell..."); });
            return;
        }

        _ws = ws;
        Render();
    }

    private (double X, double Y, double Z, double Rx, double Ry, double Rz)? GetCurrentBasePose()
    {
        if (DataContext is MainViewModel vm &&
            vm.LatestBasePoseMm is Pose3 p)
        {
            return (p.X, p.Y, p.Z, p.Rx, p.Ry, p.Rz);
        }

        // (optional fallback) if you ever bind directly to RobotStatusViewModel:
        if (DataContext is RobotStatusViewModel s &&
            s.LatestBasePoseMm is Pose3 p2)
        {
            return (p2.X, p2.Y, p2.Z, p2.Rx, p2.Ry, p2.Rz);
        }

        return null;
    }

    #endregion


    #region UIHandlers

    private void UpdateStatus(string msg)
    {
        // TxtStatus.Text = msg;
    }


    #endregion

    #region Render

    private void Render()
    {
        if (CanvasGrid == null) return;

        if (_ws is null)
        {
            CanvasGrid.Width = CanvasGrid.Height = 800;
            OverlayCanvas.Width = OverlayCanvas.Height = 800;
            return;
        }

        RenderWorkspaceLayer();
        RenderOverlayLayer();
    }

    public async Task ShowTcpPosesAsync(IReadOnlyList<TcpPose> poses)
    {
        _tcpPoses = poses;
        if (!Dispatcher.CheckAccess())
            await Dispatcher.InvokeAsync(RenderOverlayLayer);
        else
            RenderOverlayLayer();
    }


    public async Task ShowWorkspaceImageAsync(byte[]? png)
    {
        _workspacePng = png;

        if (png is { Length: > 0 })
        {
            var hash = System.HashCode.Combine(png.Length, png[0], png[^1]); // cheap-ish
            if (hash != _workspacePngHash)
            {
                _workspacePngHash = hash;

                // decode off UI thread
                var bmp = await Task.Run(() => PngBytesToBitmapImage(png));

                await Dispatcher.InvokeAsync(() =>
                {
                    _workspaceBitmap = bmp;
                    RenderWorkspaceLayer();
                    RenderOverlayLayer();
                });
                return;
            }
        }

        // if no change, don't re-decode, and don't full Render()
    }


    private static BitmapSource PngBytesToBitmapImage(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void EnsureWorkspaceImageControl()
    {
        if (_workspaceImage != null) return;

        _workspaceImage = new Image
        {
            Stretch = Stretch.None,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(_workspaceImage, BitmapScalingMode.NearestNeighbor);
        CanvasGrid.Children.Add(_workspaceImage);
    }

    private void RenderWorkspaceLayer()
    {
        if (_ws is null) return;
        if (_workspaceBitmap is null) return;

        EnsureWorkspaceImageControl();

        _workspaceImage!.Source = _workspaceBitmap;
        CanvasGrid.Width = _workspaceBitmap.PixelWidth;
        CanvasGrid.Height = _workspaceBitmap.PixelHeight;
        OverlayCanvas.Width = _workspaceBitmap.PixelWidth;
        OverlayCanvas.Height = _workspaceBitmap.PixelHeight;

        _workspaceImage.Width = _workspaceBitmap.PixelWidth;
        _workspaceImage.Height = _workspaceBitmap.PixelHeight;

        Canvas.SetLeft(_workspaceImage, 0);
        Canvas.SetTop(_workspaceImage, 0);

    }

    private void RenderOverlayLayer()
    {
        OverlayCanvas.Children.Clear();

        if (_tcpPoses is null || _tcpPoses.Count == 0) return;


        const double tcpWidthMm = 2.5; // across push axis
        const double tcpLengthMm = 50.0; // along push axis
        var hx = tcpLengthMm; // default for horizontal; we rotate for vertical
        var hy = tcpWidthMm;

        const double degToRad = Math.PI / 180.0;


        static (double x, double y) Rot(double x, double y, double c, double s)
        {
            return (x * c - y * s, x * s + y * c);
        }

        foreach (var pose in _tcpPoses)
        {
            var cx = pose.yMm;
            var cy = pose.xMm;
            var rad = pose.rotDeg * degToRad + (Math.PI / 2.0);
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);

            var p0 = Rot(-hy, -hx, cos, sin);
            var p1 = Rot(hy, -hx, cos, sin);
            var p2 = Rot(hy, hx, cos, sin);
            var p3 = Rot(-hy, hx, cos, sin);

            var poly = new Polygon
            {
                Fill = Brushes.Red,
                Stroke = Brushes.Red,
                StrokeThickness = 0.5,
                Opacity = 0.9,
                Points = new PointCollection
                {
                    new Point(cx + p0.x, cy + p0.y),
                    new Point(cx + p1.x, cy + p1.y),
                    new Point(cx + p2.x, cy + p2.y),
                    new Point(cx + p3.x, cy + p3.y)
                }
            };
            OverlayCanvas.Children.Add(poly);
        }

    }


    #endregion
}
