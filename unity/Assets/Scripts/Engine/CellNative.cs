// Declaraciones P/Invoke de la API C del motor (engine/include/cell/cell_api.h).
// La biblioteca nativa es Assets/Plugins/x86_64/libcellengine.so (la copia scripts/build.sh).
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Cell.Engine
{
    internal static class CellNative
    {
        const string Lib = "cellengine";

        [DllImport(Lib)] public static extern IntPtr cell_version();
        [DllImport(Lib)] public static extern IntPtr cell_last_error();
        [DllImport(Lib)] public static extern IntPtr cell_create(byte[] modelPath);
        [DllImport(Lib)] public static extern IntPtr cell_create_from_string(byte[] modelJson);
        [DllImport(Lib)] public static extern void cell_destroy(IntPtr h);
        [DllImport(Lib)] public static extern IntPtr cell_describe(IntPtr h);

        [DllImport(Lib)] public static extern int cell_species_count(IntPtr h);
        [DllImport(Lib)] public static extern int cell_reaction_count(IntPtr h);
        [DllImport(Lib)] public static extern int cell_observable_count(IntPtr h);
        [DllImport(Lib)] public static extern int cell_signal_count(IntPtr h);

        [DllImport(Lib)] public static extern void cell_reset(IntPtr h);
        [DllImport(Lib)] public static extern double cell_time(IntPtr h);
        [DllImport(Lib)] public static extern int cell_advance(IntPtr h, double dt, int maxSteps);

        [DllImport(Lib)] public static extern int cell_get_concentrations(IntPtr h, [Out] double[] o, int n);
        [DllImport(Lib)] public static extern int cell_get_fluxes(IntPtr h, [Out] double[] o, int n);
        [DllImport(Lib)] public static extern int cell_get_delta_g(IntPtr h, [Out] double[] o, int n);
        [DllImport(Lib)] public static extern int cell_get_signals(IntPtr h, [Out] double[] o, int n);
        [DllImport(Lib)] public static extern int cell_get_observables(IntPtr h, [Out] double[] o, int n);
        [DllImport(Lib)] public static extern int cell_set_concentrations(IntPtr h, double[] v, int n);

        [DllImport(Lib)] public static extern int cell_set_concentration(IntPtr h, byte[] id, double value);
        [DllImport(Lib)] public static extern int cell_set_parameter(IntPtr h, byte[] id, double value);
        [DllImport(Lib)] public static extern double cell_get_parameter(IntPtr h, byte[] id);
        [DllImport(Lib)] public static extern int cell_set_enzyme_factor(IntPtr h, byte[] id, double factor);
        [DllImport(Lib)] public static extern double cell_get_enzyme_factor(IntPtr h, int reaction);
        [DllImport(Lib)] public static extern int cell_apply_scenario(IntPtr h, byte[] id);
        [DllImport(Lib)] public static extern double cell_flux_control(IntPtr h, int target, int enzyme, double settle);

        /// <summary>Cadena UTF-8 terminada en cero para pasar al motor.</summary>
        public static byte[] Utf8(string s) => Encoding.UTF8.GetBytes((s ?? "") + "\0");

        /// <summary>Lee una cadena UTF-8 devuelta por el motor.</summary>
        public static string Str(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int len = 0;
            while (Marshal.ReadByte(p, len) != 0) len++;
            var buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }
    }
}
