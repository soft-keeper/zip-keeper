using System.Reflection;

namespace ZipKeeper.Helpers
{
    public static class AppInfo
    {
        public static string Version
        {
            get
            {
                var version = typeof(AppInfo).Assembly.GetName().Version;
                return version != null ? $"{version.Major}.{version.Minor}.{version.Build}" : "1.1.1";
            }
        }
    }
}
