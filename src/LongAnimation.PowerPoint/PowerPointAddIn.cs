using System.Runtime.InteropServices;

namespace LongAnimation.PowerPoint;

[ComVisible(true)]
[Guid("B65AD801-ABAF-11D0-BB8B-00A0C90F2744")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IDTExtensibility2
{
    [DispId(1)]
    void OnConnection([In, MarshalAs(UnmanagedType.IDispatch)] object application, [In] int connectMode,
        [In, MarshalAs(UnmanagedType.IDispatch)] object addInInstance,
        [In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);

    [DispId(2)]
    void OnDisconnection([In] int removeMode,
        [In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);

    [DispId(3)]
    void OnAddInsUpdate([In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);

    [DispId(4)]
    void OnStartupComplete([In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);

    [DispId(5)]
    void OnBeginShutdown([In, MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_VARIANT)] ref Array custom);
}

[ComVisible(true)]
[Guid("000C0396-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IRibbonExtensibility
{
    [DispId(1)]
    [return: MarshalAs(UnmanagedType.BStr)]
    string GetCustomUI([MarshalAs(UnmanagedType.BStr)] string ribbonId);
}

[ComVisible(true)]
[Guid("B45B7A2C-6FE6-4D9C-93DD-3A27AFC15311")]
[InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IRibbonCallbacks
{
    [DispId(1)]
    void OpenEditor([MarshalAs(UnmanagedType.IDispatch)] object control);
}

[ComVisible(true)]
[Guid("96B74154-EB35-44D5-A696-B3A4B3BE38C2")]
[ProgId("LongAnimation.PowerPointAddIn")]
[ClassInterface(ClassInterfaceType.None)]
[ComDefaultInterface(typeof(IRibbonCallbacks))]
public sealed class PowerPointAddIn : IDTExtensibility2, IRibbonExtensibility, IRibbonCallbacks
{
    private object? _application;
    private PowerPointEditor? _editor;

    public void OnConnection(object application, int connectMode, object addInInstance, ref Array custom) =>
        _application = application;

    public void OnDisconnection(int removeMode, ref Array custom) => Disconnect();
    public void OnAddInsUpdate(ref Array custom) { }
    public void OnStartupComplete(ref Array custom) { }
    public void OnBeginShutdown(ref Array custom) => Disconnect();

    public string GetCustomUI(string ribbonId) => """
        <customUI xmlns="http://schemas.microsoft.com/office/2009/07/customui">
          <ribbon>
            <tabs>
              <tab id="LongAnimationTab" label="Long Animation">
                <group id="LongAnimationGroup" label="Video nhiều lớp">
                  <button id="LongAnimationEditor" label="Chỉnh cảnh và xuất video"
                          size="large" imageMso="SlideShowFromBeginning" onAction="OpenEditor"/>
                </group>
              </tab>
            </tabs>
          </ribbon>
        </customUI>
        """;

    public void OpenEditor(object control)
    {
        if (_application is null)
        {
            MessageBox.Show("PowerPoint chưa kết nối với add-in.", "Long Animation", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            if (_editor is { IsDisposed: false })
            {
                _editor.Activate();
                return;
            }

            _editor = new PowerPointEditor(_application);
            _editor.FormClosed += (_, _) => _editor = null;
            _editor.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Long Animation — lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Disconnect()
    {
        _editor?.Shutdown();
        _editor = null;
        _application = null;
    }
}
