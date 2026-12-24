using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OleData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace AudioCut
{
    // Use Explorer's actual folder drop handler without taking over the mouse.
    internal static class ShellDrop
    {
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IDropTarget target);
        }

        [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDropTarget
        {
            void DragEnter(OleData data, int keys, long point, ref DragDropEffects effect);
            void DragOver(int keys, long point, ref DragDropEffects effect);
            void DragLeave();
            void Drop(OleData data, int keys, long point, ref DragDropEffects effect);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

        internal static DragDropEffects Copy(object data, DragDropEffects allowed)
        {
            string folder = Directory.CreateDirectory("接收文件夹").FullName;
            IShellItem item;
            Guid shellItem = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(folder,IntPtr.Zero,ref shellItem,out item);
            try
            {
                var ui = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"); // BHID_SFUIObject
                Guid drop = typeof(IDropTarget).GUID;
                IDropTarget target;
                item.BindToHandler(IntPtr.Zero,ref ui,ref drop,out target);
                try
                {
                    var effect = allowed;
                    target.DragEnter((OleData)data,9,0,ref effect);
                    if (effect != DragDropEffects.Copy) { target.DragLeave(); return DragDropEffects.None; }
                    target.Drop((OleData)data,8,0,ref effect);
                    return effect;
                }
                finally { Marshal.ReleaseComObject(target); }
            }
            finally { Marshal.ReleaseComObject(item); }
        }
    }
}
