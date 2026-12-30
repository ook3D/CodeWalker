using System;
using System.Linq;

namespace CodeWalker.Rendering
{
    public enum UpscaleMode
    {
        Off,
        DlssQuality,
        DlssBalanced,
        DlssPerformance,
        FsrQuality,
        FsrBalanced,
        FsrPerformance,
    }

    public enum UpscalerType { None, Dlss, Fsr }
    public enum UpscaleQuality { Quality, Balanced, Performance }

    /// <summary>What the options offer and the settings hold, eg "DLSS Quality".</summary>
    public static class UpscaleModes
    {
        public static UpscalerType GetUpscaler(this UpscaleMode mode) => mode switch
        {
            UpscaleMode.Off => UpscalerType.None,
            < UpscaleMode.FsrQuality => UpscalerType.Dlss,
            _ => UpscalerType.Fsr,
        };

        /// <summary>The quality level of a mode that is not Off.</summary>
        public static UpscaleQuality GetQuality(this UpscaleMode mode) => (UpscaleQuality)(((int)mode - 1) % 3);

        public static string GetName(this UpscaleMode mode)
        {
            return (mode == UpscaleMode.Off) ? "Off" : mode.GetUpscaler().ToString().ToUpperInvariant() + " " + mode.GetQuality();
        }

        /// <summary>The mode with the given name, or Off when there is none.</summary>
        public static UpscaleMode Parse(string name)
        {
            return Enum.GetValues<UpscaleMode>().FirstOrDefault(mode => mode.GetName().Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The modes to offer, Off first.</summary>
        public static UpscaleMode[] GetAvailable(Func<UpscalerType, bool> isSupported)
        {
            return Enum.GetValues<UpscaleMode>().Where(mode => (mode == UpscaleMode.Off) || isSupported(mode.GetUpscaler())).ToArray();
        }

        /// <summary>
        /// What to save for the selected mode. Off keeps the saved mode if this system can't run it, so that it is still
        /// there when the settings go back to one that can.
        /// </summary>
        public static UpscaleMode GetModeToSave(UpscaleMode selected, UpscaleMode saved, UpscaleMode[] available)
        {
            return ((selected == UpscaleMode.Off) && !available.Contains(saved)) ? saved : selected;
        }
    }
}
