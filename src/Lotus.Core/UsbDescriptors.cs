using System;
using System.Collections.Generic;
using Lotus.Core.Native;
using Microsoft.Win32.SafeHandles;

namespace Lotus.Core
{
    /// <summary>
    /// Reads a device's descriptors straight from the hub it is plugged into. This
    /// works the moment the device appears on the bus, before Windows has loaded a
    /// driver for it, and it still works while the device is disabled. LOTUS uses
    /// it to decide about a device without waiting for Windows to list its functions.
    /// </summary>
    public static partial class UsbDescriptors
    {
        private static readonly Guid HubInterface = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");

        private const uint IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION = 0x00220410;
        private const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX = 0x00220448;
        private const uint IOCTL_USB_HUB_CYCLE_PORT = 0x00220444;
        private const int ConnectionInfoSize = 35;
        private const int RequestHeaderSize = 12;
        private const int MaxConfigurations = 8;
        private const byte ConfigurationDescriptorType = 2;

        /// <summary>Reads the descriptors of a connected device by its instance ID. Returns null on failure.</summary>
        public static UsbDescriptorInfo ReadById(string instanceId)
        {
            if (CfgMgr.CM_Locate_DevNodeW(out int node, instanceId, CfgMgr.CM_LOCATE_DEVNODE_NORMAL) !=
                CfgMgr.CR_SUCCESS)
            {
                return null;
            }
            return Read(node);
        }

        /// <summary>
        /// Reads the descriptors of the device behind a device node. Returns null
        /// when the hub does not answer, which the caller treats as "not known yet".
        /// </summary>
        internal static UsbDescriptorInfo Read(int node)
        {
            try
            {
                if (CfgMgr.CM_Get_Parent(out int parent, node, 0) != CfgMgr.CR_SUCCESS) return null;
                string parentId = CfgMgr.GetDeviceId(parent);
                if (string.IsNullOrEmpty(parentId)) return null;
                // For a USB device the "address" Windows keeps is the hub port it sits in.
                if (!CfgMgr.TryGetInt(node, CfgMgr.CM_DRP_ADDRESS, out int port) || port <= 0 || port > 255) return null;

                foreach (string path in CfgMgr.GetInterfacePaths(HubInterface, parentId))
                {
                    UsbDescriptorInfo info = ReadFromHub(path, port);
                    if (info != null) return info;
                }
                return null;
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException ||
                                       ex is ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Makes the hub drop the device and detect it again, as if it had been
        /// unplugged and plugged back in. Needs administrator rights.
        /// </summary>
        internal static bool CyclePort(int node)
        {
            try
            {
                if (CfgMgr.CM_Get_Parent(out int parent, node, 0) != CfgMgr.CR_SUCCESS) return false;
                string parentId = CfgMgr.GetDeviceId(parent);
                if (string.IsNullOrEmpty(parentId)) return false;
                if (!CfgMgr.TryGetInt(node, CfgMgr.CM_DRP_ADDRESS, out int port) || port <= 0 || port > 255) return false;

                foreach (string path in CfgMgr.GetInterfacePaths(HubInterface, parentId))
                {
                    using (SafeFileHandle hub = Kernel.CreateFileW(path, Kernel.GENERIC_WRITE,
                               Kernel.FILE_SHARE_READ | Kernel.FILE_SHARE_WRITE, IntPtr.Zero, Kernel.OPEN_EXISTING,
                               0, IntPtr.Zero))
                    {
                        if (hub.IsInvalid) continue;
                        // USB_CYCLE_PORT_PARAMS: the port number, then a status the hub fills in.
                        var request = new byte[8];
                        BitConverter.GetBytes(port).CopyTo(request, 0);
                        if (Kernel.DeviceIoControl(hub, IOCTL_USB_HUB_CYCLE_PORT, request, request.Length, request,
                                request.Length, out int _, IntPtr.Zero))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException ||
                                       ex is ArgumentException)
            {
                return false;
            }
        }

        private static UsbDescriptorInfo ReadFromHub(string hubPath, int port)
        {
            using (SafeFileHandle hub = Kernel.CreateFileW(hubPath, Kernel.GENERIC_WRITE,
                       Kernel.FILE_SHARE_READ | Kernel.FILE_SHARE_WRITE, IntPtr.Zero, Kernel.OPEN_EXISTING, 0,
                       IntPtr.Zero))
            {
                if (hub.IsInvalid) return null;

                var connection = new byte[ConnectionInfoSize];
                BitConverter.GetBytes(port).CopyTo(connection, 0);
                if (!Kernel.DeviceIoControl(hub, IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, connection,
                        connection.Length, connection, connection.Length, out int returned, IntPtr.Zero) ||
                    returned < 22)
                {
                    return null;
                }
                // Connection status sits at offset 31. Zero means nothing is plugged into the port.
                if (returned >= ConnectionInfoSize && BitConverter.ToInt32(connection, 31) == 0) return null;

                var info = new UsbDescriptorInfo
                {
                    DeviceClass = connection[8],
                    DeviceSubClass = connection[9],
                    DeviceProtocol = connection[10],
                    Configurations = connection[21]
                };

                int configurations = Math.Max(1, Math.Min((int)connection[21], MaxConfigurations));
                bool any = false;
                bool all = true;
                var raw = new List<byte[]>();
                for (int index = 0; index < configurations; index++)
                {
                    byte[] descriptor = ReadConfiguration(hub, port, index);
                    if (descriptor == null)
                    {
                        all = false;
                        continue;
                    }
                    any = true;
                    raw.Add(descriptor);
                    ParseConfiguration(descriptor, info.Interfaces);
                }
                // The device descriptor sits in the answer right after the port number.
                // A fingerprint from only some of the configurations would differ from
                // one made when all of them answered, so then there is none.
                if (any && all)
                {
                    var device = new byte[18];
                    Array.Copy(connection, 4, device, 0, 18);
                    info.Fingerprint = UsbFingerprint.Compute(device, raw);
                }
                return any ? info : null;
            }
        }

        private static byte[] ReadConfiguration(SafeFileHandle hub, int port, int index)
        {
            int size = 1024;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var request = new byte[RequestHeaderSize + size];
                BitConverter.GetBytes(port).CopyTo(request, 0);
                // Setup packet: request type and request are filled in by the hub driver.
                BitConverter.GetBytes((ushort)((ConfigurationDescriptorType << 8) | index)).CopyTo(request, 6);
                BitConverter.GetBytes((ushort)0).CopyTo(request, 8);
                BitConverter.GetBytes((ushort)size).CopyTo(request, 10);
                if (!Kernel.DeviceIoControl(hub, IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION, request,
                        request.Length, request, request.Length, out int returned, IntPtr.Zero))
                {
                    return null;
                }
                int length = returned - RequestHeaderSize;
                if (length < 9 || request[RequestHeaderSize + 1] != ConfigurationDescriptorType) return null;

                int total = BitConverter.ToUInt16(request, RequestHeaderSize + 2);
                if (total > length && total > size && attempt == 0)
                {
                    // The descriptor is longer than the first guess. Ask again for all of it.
                    size = total;
                    continue;
                }
                var descriptor = new byte[Math.Min(length, Math.Max(total, 9))];
                Array.Copy(request, RequestHeaderSize, descriptor, 0, descriptor.Length);
                return descriptor;
            }
            return null;
        }

    }
}
