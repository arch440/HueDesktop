using Microsoft.UI.Xaml;

namespace HueDesktop;

public partial class App : Application
{
    public static MainWindow? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        string[] commandLine = Environment.GetCommandLineArgs();
        int rgbIndex = Array.FindIndex(commandLine, argument => argument == "--memory-rgb");
        int resultIndex = Array.FindIndex(commandLine, argument => argument == "--result");

        if (rgbIndex >= 0 && resultIndex >= 0
            && rgbIndex + 1 < commandLine.Length
            && resultIndex + 1 < commandLine.Length)
        {
            _ = RunElevatedMemoryRgbHelperAsync(
                commandLine[rgbIndex + 1],
                commandLine[resultIndex + 1]);
            return;
        }

        MainWindow = new MainWindow();
        MainWindow.Activate();
    }

    private static async Task RunElevatedMemoryRgbHelperAsync(string rgbArgument, string resultPath)
    {
        try
        {
            string[] rgb = rgbArgument.Split(',');
            if (rgb.Length != 3
                || !byte.TryParse(rgb[0], out byte red)
                || !byte.TryParse(rgb[1], out byte green)
                || !byte.TryParse(rgb[2], out byte blue))
            {
                throw new InvalidOperationException("RGB must contain three values from 0 to 255.");
            }

            using var controller = new RGBController();
            if (!controller.IsPawnIOAvailable)
            {
                throw new InvalidOperationException(controller.MemoryRgbDiagnostic);
            }

            await controller.SetMemoryRgbAsync(red, green, blue);
            await File.WriteAllTextAsync(resultPath, "OK");
        }
        catch (Exception exception)
        {
            try
            {
                await File.WriteAllTextAsync(resultPath, $"ERROR:{exception.Message}");
            }
            catch
            {
            }
        }
        finally
        {
            await Task.Delay(250);
            Environment.Exit(0);
        }
    }
}
