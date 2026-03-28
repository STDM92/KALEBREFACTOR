using System.IO;
using System.Windows;
using System.Xml.Linq;

using NLog;

using Rosendahl.Logging.Ui;

namespace Rosendahl.Logging;

public static class RosendahlNlogBootstrapper
{
    private static bool _initialized;

    /// <summary>
    /// <para>
    /// Initializes NLog using configuration from json
    /// and registers all custom logging components.
    /// </para>
    /// Must be called once at application startup.
    /// </summary>
    /// <param name="filePath">
    /// File path to the NLog xml configuration file.
    /// If null or whitespace, the default will be loaded:
    /// {BaseDirectory}/Configs/NLog.config
    /// </param>
    /// <returns>
    /// True if already initialised or if initialising was successful.
    /// False if initialising failed or LogManager.Configuration stays null.
    /// </returns>
    public static bool InitializeFromConfigurationFile(string? filePath = null)
    {
        if (_initialized)
        {
            return true;
        }
        // Standard path if no path is given
        if (string.IsNullOrWhiteSpace(filePath))
        {
            filePath = Path.Combine(AppContext.BaseDirectory, "Configs", "NLog.config");
        }

        if (!File.Exists(filePath))
        {
            MessageBox.Show(
                $"NLog config file not found:\n{filePath}\n\nNo UI messages or logs available",
                "NLog init failed");

            return false;
        }

        // Create folders for internalLogFile and fileTargets from the XML
        EnsureDirectoriesExistFromXml(filePath);

        // Register custom targets + load config
        LogManager.Setup()
            .SetupExtensions(ext =>
            {
                ext.RegisterTarget<UiNLogTarget>("UiLog");
            })
            .LoadConfigurationFromFile(filePath);

        _initialized = LogManager.Configuration != null;

        if (!_initialized)
        {
            MessageBox.Show(
                "NLog config couldn't be loaded, configuration is NULL\n" +
                "No UI messages or logs available",
                "NLog init failed");
        }

        return _initialized;
    }

    /// <summary>
    /// Reads the NLog.config (XML) and creates folders for internalLogFile
    /// and all file targets (fileName attributes).
    /// </summary>
    private static void EnsureDirectoriesExistFromXml(string configFilePath)
    {
        try
        {
            var doc = XDocument.Load(configFilePath);
            var root = doc.Root;
            if (root == null)
                return;

            var internalLogFile = (string?)root.Attribute("internalLogFile");
            CreateDirectoryFromFilePath(internalLogFile);

            var targetsElement = root.Element("targets");
            if (targetsElement != null)
            {
                foreach (var target in targetsElement.Elements("target"))
                {
                    var fileNameAttr = (string?)target.Attribute("fileName");
                    CreateDirectoryFromFilePath(fileNameAttr);
                }
            }
        }
        catch
        {
            // Intentionally swallowed – missing directories should not kill app startup
        }
    }

    private static void CreateDirectoryFromFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(filePath);
            var directory = Path.GetDirectoryName(expanded);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }
        catch
        {
            // Consciously accepting – logging must not kill app startup
        }
    }

    /// <summary>
    ///     Clean shutdown of NLog (flush & close targets).
    ///     Should be called on application exit.
    /// </summary>
    public static void Shutdown()
    {
        LogManager.Shutdown();
        _initialized = false;
    }
}
