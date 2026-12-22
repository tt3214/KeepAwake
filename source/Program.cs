using System;
using KeepAwake.UI;
using WUH.Shared;

namespace KeepAwake
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("Keep Awake", () => new MainForm(args));
    }
}
