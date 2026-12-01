using System.Management;
using Visuality;
using Vortice.DXGI;

namespace Aimmy2.Class
{
    internal class GetSpecs
    {
        // Reference: https://www.youtube.com/watch?v=rou471Evuzc
        // Nori
        public static string? GetSpecification(string HardwareClass, string Syntax)
        {
            try
            {
                if (HardwareClass == "Win32_VideoController" && Syntax == "Name")
                {
                    return GetActiveGpuName();
                }
                using ManagementObjectSearcher searcher = new("root\\CIMV2", "SELECT * FROM " + HardwareClass);
                using var results = searcher.Get();
                foreach (ManagementObject item in results)
                {
                    using (item)
                        return Convert.ToString(item[Syntax])?.Trim();
                }
                return "Not Found";
            }
            catch (Exception e)
            {
                new NoticeBar(e.Message, 10000).Show();
                return "Not Found";
            }
        }
        private static string GetActiveGpuName()
        {
            try
            {
                using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

                for (uint i = 0; factory.EnumAdapters1(i, out IDXGIAdapter1 adapter).Success; i++)
                {
                    using var ownedAdapter = adapter;
                    AdapterDescription1 desc = ownedAdapter.Description1;
                    if ((desc.Flags & AdapterFlags.Software) == 0)
                    {
                        return desc.Description.Trim();
                    }
                }

                return "GPU Not Found";
            }
            catch (Exception e)
            {
                new NoticeBar($"DXGI Error: {e.Message}", 10000).Show();
                return "GPU Error";
            }
        }
    }
}
