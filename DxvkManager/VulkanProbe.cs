using System.Runtime.InteropServices;
using System.Text;

namespace DxvkManager;

public static class VulkanProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct InstanceInfo
    {
        public uint SType;
        public IntPtr Next;
        public uint Flags;
        public IntPtr ApplicationInfo;
        public uint LayerCount;
        public IntPtr LayerNames;
        public uint ExtensionCount;
        public IntPtr ExtensionNames;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CreateInstance(ref InstanceInfo info, IntPtr allocator, out IntPtr instance);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DestroyInstance(IntPtr instance, IntPtr allocator);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int EnumerateDevices(IntPtr instance, ref uint count, IntPtr devices);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GetProperties(IntPtr device, IntPtr properties);

    public static string Check()
    {
        IntPtr library = IntPtr.Zero, instance = IntPtr.Zero, devices = IntPtr.Zero, properties = IntPtr.Zero;
        DestroyInstance? destroy = null;
        try
        {
            var loader = Path.Combine(Environment.SystemDirectory, "vulkan-1.dll");
            if (!File.Exists(loader) || !NativeLibrary.TryLoad(loader, out library))
                return "Vulkan loader not found. Check your graphics driver.";
            T Export<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
            var create = Export<CreateInstance>("vkCreateInstance");
            destroy = Export<DestroyInstance>("vkDestroyInstance");
            var enumerate = Export<EnumerateDevices>("vkEnumeratePhysicalDevices");
            var getProperties = Export<GetProperties>("vkGetPhysicalDeviceProperties");
            var info = new InstanceInfo { SType = 1 };
            if (create(ref info, IntPtr.Zero, out instance) != 0 || instance == IntPtr.Zero)
            { instance = IntPtr.Zero; return "Vulkan loader found, but instance creation failed."; }
            uint count = 0;
            if (enumerate(instance, ref count, IntPtr.Zero) != 0 || count == 0 || count > 64)
                return "Vulkan loader found, but no usable devices were reported.";
            devices = Marshal.AllocHGlobal(checked((int)count * IntPtr.Size));
            if (enumerate(instance, ref count, devices) != 0) return "Could not enumerate Vulkan devices.";
            properties = Marshal.AllocHGlobal(4096);
            var descriptions = new List<string>();
            for (int i = 0; i < count; i++)
            {
                getProperties(Marshal.ReadIntPtr(devices, i * IntPtr.Size), properties);
                uint version = unchecked((uint)Marshal.ReadInt32(properties));
                var bytes = new byte[256];
                Marshal.Copy(IntPtr.Add(properties, 20), bytes, 0, bytes.Length);
                int end = Array.IndexOf(bytes, (byte)0);
                string name = Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
                descriptions.Add($"{name} · Vulkan {(version >> 22) & 0x7f}.{(version >> 12) & 0x3ff}");
            }
            return string.Join("\n", descriptions) + "\nDevice features and game compatibility still need verification.";
        }
        catch (Exception ex) { return "Vulkan check unavailable: " + ex.Message; }
        finally
        {
            if (properties != IntPtr.Zero) Marshal.FreeHGlobal(properties);
            if (devices != IntPtr.Zero) Marshal.FreeHGlobal(devices);
            if (instance != IntPtr.Zero) destroy?.Invoke(instance, IntPtr.Zero);
            if (library != IntPtr.Zero) NativeLibrary.Free(library);
        }
    }
}
