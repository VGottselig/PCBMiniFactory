using System.Reflection;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Version of the running build, given by the tag of a release.</summary>
    public static class AppVersion
    {
        public static string Text { get; } =
            typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

        /// <summary>Window title: name with version.</summary>
        public static string Title(string app) => Text.Length == 0 ? app : app + " " + Text;
    }
}
