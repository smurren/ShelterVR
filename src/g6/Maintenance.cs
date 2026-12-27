using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyProduct("ShelterVR")]

internal static class Maintenance
{
    static ProcessStartInfo Command()
    {
        string folder=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        return new ProcessStartInfo(Path.Combine(folder,"ShelterVR.exe"),"--manage") {
            WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true
        };
    }

    [STAThread]
    static int Main()
    {
        try {
            using (Process child=Process.Start(Command())) { return 0; }
        } catch (Exception error) {
            Console.Error.WriteLine(error);
            MessageBox.Show("Could not open ShelterVR maintenance. Extract the entire ZIP and keep both applications in the same folder.",
                "ShelterVR maintenance",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
