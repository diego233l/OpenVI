using System;
using System.Windows.Forms;

namespace OpenVI
{
    static class Program
    {
        // Registro de errores junto al ejecutable (para poder diagnosticar fallos)
        public static void Log(Exception ex)
        {
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "openvi_errores.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex + "\r\n\r\n"); } catch (Exception) { }
        }
        [STAThread]
        static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { Log(e.Exception); MessageBox.Show(e.Exception.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); };
            try { Application.Run(new MainForm(args)); Environment.Exit(0); /* que ningún hilo de fondo mantenga vivo el proceso */ }
            catch (Exception ex)
            {
                try { var d = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenVI"); System.IO.Directory.CreateDirectory(d); System.IO.File.WriteAllText(System.IO.Path.Combine(d, "error.txt"), ex.ToString()); } catch (Exception) { }
                MessageBox.Show("OpenVI no pudo arrancar:\n\n" + ex, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
