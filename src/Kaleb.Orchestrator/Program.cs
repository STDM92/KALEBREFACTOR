using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;


using NLog;

using KALEB.CameraSim;
using KALEB.CameraSim.Abstractions;
using KALEB.Coordinates;
using Rosendahl.Logging.Ui;
using Rosendahl.Logging;
using KALEB.Pathfinding;
using KALEB.PLC_TCP_Communication;
using KALEB.Camera_TCP_Communication;
using KALEB.RobotController;
using KALEB.RobotController.RobotAdapters.Simulator;
using KALEB.RobotController.RobotAdapters.UR20;
using KALEB.Coordinates.Orientation;
using KALEB.UI.Wpf;
using KALEB.Workspace;
using KALEB.ImageProcessor;
using KALEB.UI.Wpf.Abstractions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KALEB.Orchestrator;

public static class Program
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    [STAThread]
    public static void Main(string[]? args = null)
    {
        // ---------------- Configuration ----------------
        var env = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                  ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                  ?? "Production";

        var userConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "KALEB",
            "appsettings.user.json");

        // ---------------- Initialise Config File ----------------
        var builder = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("Configs/appsettings.json", optional: true, reloadOnChange: true)
            .AddJsonFile(userConfigPath, optional: true, reloadOnChange: true);

        if (string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddJsonFile("Configs/appsettings.Development.json", optional: true, reloadOnChange: true);
        }

        builder
            .AddEnvironmentVariables("KALEB_")
            .AddCommandLine(args ?? Array.Empty<string>());

        var config = builder.Build();

        // ---------------- Setup Logging ----------------
        RosendahlNlogBootstrapper.InitializeFromConfigurationFile();
        logger.Info("************************* Application startup *************************");

        // ---------------- Services/DI ----------------
        var services = new ServiceCollection();

        // ***** Options binding *****
        services.AddOptions();

        services.Configure<UiLogConfig>(config.GetSection("UiLog"));
        services.Configure<RobotOptions>(config.GetSection("Robot"));
        services.Configure<PlannerOptions>(config.GetSection("Planner"));
        services.Configure<UrOptions>(config.GetSection("UrCom"));
        services.Configure<UrMotionOptions>(config.GetSection("UrMotion"));
        services.Configure<UrHomeOptions>(config.GetSection("UrHome"));
        services.Configure<PushFlowOptions>(config.GetSection("PushFlow"));
        services.Configure<FramesOptions>(config.GetSection("Frames"));
        services.Configure<WallOptions>(config.GetSection("Wall"));
        services.Configure<ToolGeometryOptions>(config.GetSection("ToolGeometry"));
        // Bind Risk for ImageProcessor from Planner section (Planner: { PlannerKey, Risk })
        services.Configure<CostMapOptions>(config.GetSection("Planner"));
        // Workspace and chute options
        services.Configure<WorkspaceOptions>(config.GetSection("WorkspaceOptions"));
        services.Configure<KALEB.Workspace.WorkspaceObjectOptions>(config.GetSection("WorkspaceObjectOptions"));
        services.Configure<PlcComConfig>(config.GetSection("PlcCom"));
        services.Configure<CameraComConfig>(config.GetSection("CameraCom"));

        // ***** Services registration *****

        // Log Service
        services.AddSingleton<IUiLogService, UiLogService>();
        services.AddSingleton<IExceptionDialogService, ExceptionDialogService>();
        services.AddTransient<LogListViewModel>();

        // App restart
        services.AddSingleton<IAppRestartService, AppRestartService>();

        // PLC connection / communication
        services.AddSingleton<IPlcSendData, PlcSendData>();
        services.AddSingleton<IPlcReceiveData, PlcReceiveData>();
        services.AddSingleton<IPlcComService, PlcComService>();

        // Frames
        services.AddSingleton<IFrameService, FrameService>();
        services.AddSingleton<IMoveFrameMapper, MoveFrameMapper>();

        // Core services
        services.AddSingleton<PushFlowExecutor>();
        services.AddSingleton<IStepPlanner, StepPlanner>();
        services.AddSingleton<IRobotLink, RobotLink>();

        // Planner: always resolve keyed "astar" implementation; internal mode switching is handled via PlannerOptions
        services.AddKeyedSingleton<IPathPlanningService>(
            "astar",
            (sp, _) =>
            {
                var img = sp.GetRequiredService<IStackImageProcessor>();
                var po = sp.GetRequiredService<IOptions<PlannerOptions>>().Value ?? new PlannerOptions();
                po.Normalize();
                return new PathPlanningServiceAStar(
                    img,
                    po.PlannerKey,
                    po.TurnPenalty,
                    po.FirstAxisPreference,
                    po.FirstAxisBias);
            });
        services.AddSingleton<IPathPlanningService>(sp =>
            sp.GetRequiredKeyedService<IPathPlanningService>("astar"));

        // Workspace loader
        services.AddSingleton<IWorkspaceLoader, JsonWorkspaceLoader>();

        // Image processing
        services.AddSingleton<IStackImageProcessor, StackImageProcessor>();

        // ---------------- Robot adapters ----------------
        // Keyed adapters
        services.AddKeyedSingleton<IRobotAdapter, RobotAdapterSim>("sim");
        services.AddKeyedSingleton<IRobotAdapter>(
            "ur20",
            (sp, _) => new Ur20Adapter(
                sp.GetRequiredService<IOptions<UrOptions>>().Value,
                sp.GetRequiredService<IOptions<UrMotionOptions>>().Value,
                sp.GetRequiredService<IMoveFrameMapper>()));

        services.AddSingleton<IRobotAdapter>(sp =>
        {
            var key = sp.GetRequiredService<IOptions<RobotOptions>>().Value.AdapterKey ?? "sim";
            return sp.GetRequiredKeyedService<IRobotAdapter>(key);
        });

        // Compose controller selecting adapter by RobotOptions.AdapterKey
        services.AddSingleton<IRobotController>(sp =>
        {
            var key = sp.GetRequiredService<IOptions<RobotOptions>>().Value.AdapterKey;
            var adapter = sp.GetRequiredKeyedService<IRobotAdapter>(key);
            var pushFlow = sp.GetRequiredService<PushFlowExecutor>();
            var stepPlan = sp.GetRequiredService<IStepPlanner>();
            var link = sp.GetRequiredService<IRobotLink>();
            var mapper = sp.GetRequiredService<IMoveFrameMapper>();
            var homeOptions = sp.GetRequiredService<IOptions<UrHomeOptions>>();
            var motionOptions = sp.GetRequiredService<IOptions<KALEB.RobotController.RobotAdapters.UR20.UrMotionOptions>>();
            return new RobotOrchestrator(stepPlan, pushFlow, adapter, link, mapper, homeOptions, motionOptions);
        });

        // Camera
        services.AddSingleton<RelisteCameraState>();
        services.AddSingleton<ICameraSimSession, CameraSimSession>();
        services.AddSingleton<ICameraComService, RelisteComService>();
        services.AddSingleton<ICameraCommandService, RelisteCommandService>();
        services.AddSingleton<ICameraCalibrationService, RelisteCalibrationService>();

        // UI
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddSingleton<Func<MainWindow>>(sp => sp.GetRequiredService<MainWindow>);

        // Orchestrator
        services.AddSingleton<Orchestrator>();

        // ---------------- Build and run WPF ----------------
        var provider = services.BuildServiceProvider();
        UiLogTargetServiceLocator.ServiceProvider = provider;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        // Merge Dictionaries
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/RosendahlNextrom.WPF.Themes;component/Themes/LightRosendahlTheme.xaml")
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/RosendahlNextrom.WPF.Themes;component/Base/Styles.xaml")
        });

        var orchestrator = provider.GetRequiredService<Orchestrator>();
        var mainWindow = orchestrator.CreateMainWindow();



        // Show UI
        mainWindow.Show();

        app.Run(mainWindow);
    }
}

// Local options carriers (keep here or move to a shared project)
public sealed class RobotOptions
{
    public string AdapterKey { get; set; } = "ur20";
}


