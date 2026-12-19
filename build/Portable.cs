using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

class Portable
{
    const string VersionHash = "__SHA256__";
    [STAThread]
    static int Main()
    {
        try
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Upshift.Portable");
            string folder = Path.Combine(root, VersionHash);
            string exe = Path.Combine(folder, "Upshift.exe");
            if (!Directory.Exists(folder))
            {
                string stage = Path.Combine(root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try
                {
                    using (Stream data = Assembly.GetExecutingAssembly().GetManifestResourceStream("Upshift.zip"))
                    {
                        using (var sha = SHA256.Create())
                            if (BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "") != VersionHash)
                                throw new InvalidDataException("Upshift package checksum mismatch.");
                        data.Position = 0;
                        using (var archive = new ZipArchive(data, ZipArchiveMode.Read))
                            archive.ExtractToDirectory(stage);
                    }
                    try { Directory.Move(stage, folder); }
                    catch (IOException) { if (!File.Exists(exe)) throw; }
                }
                finally
                {
                    if (Directory.Exists(stage)) Directory.Delete(stage, true);
                }
            }
            using (var app = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = folder, UseShellExecute = false }))
            {
                app.WaitForExit();
                return app.ExitCode;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Upshift", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
