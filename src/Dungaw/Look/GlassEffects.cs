using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Graphics.Effects;

namespace Dungaw.Look;

/// The four Direct2D effects the glass is made of, described to Windows'
/// compositor as Win2D would describe them, without Win2D (which would bring
/// the whole Windows App SDK back in). The compositor asks each effect, through
/// IGraphicsEffectD2D1Interop, which Direct2D effect it is, its properties and
/// its inputs, and builds the effect itself on the graphics card.
[GeneratedComInterface]
[Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
internal partial interface IGraphicsEffectD2D1Interop
{
    [PreserveSig] int GetEffectId(out Guid id);
    [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out int mapping);
    [PreserveSig] int GetPropertyCount(out uint count);
    [PreserveSig] int GetProperty(uint index, out nint value);
    [PreserveSig] int GetSource(uint index, out nint source);
    [PreserveSig] int GetSourceCount(out uint count);
}

/// What the compositor asks an effect, answered for it: a COM object of its
/// own, since the Windows Runtime's wrapper of the effect knows only Windows
/// Runtime interfaces (and a wrapper of the effect itself would ask the effect
/// again, round and round).
[GeneratedComClass]
internal sealed partial class D2DInterop(D2DEffect effect) : IGraphicsEffectD2D1Interop
{
    public int GetEffectId(out Guid id) => effect.GetEffectId(out id);
    public int GetNamedPropertyMapping(string name, out uint index, out int mapping) => effect.GetNamedPropertyMapping(name, out index, out mapping);
    public int GetPropertyCount(out uint count) => effect.GetPropertyCount(out count);
    public int GetProperty(uint index, out nint value) => effect.GetProperty(index, out value);
    public int GetSource(uint index, out nint source) => effect.GetSource(index, out source);
    public int GetSourceCount(out uint count) => effect.GetSourceCount(out count);
}

/// One Direct2D effect: its id, its properties in Direct2D's order, its inputs.
internal abstract partial class D2DEffect : IGraphicsEffect, ICustomQueryInterface
{
    D2DInterop? _interop;

    const int S_OK = 0, E_INVALIDARG = unchecked((int)0x80070057), E_BOUNDS = unchecked((int)0x8000000B);
    static readonly Guid IPropertyValueId = new("4BD682DD-7554-40E9-9A9B-82654EDE7E62");
    static readonly Guid InteropId = typeof(IGraphicsEffectD2D1Interop).GUID;

    /// Asked for the Direct2D interface, the effect hands over its interop object.
    public unsafe CustomQueryInterfaceResult GetInterface(ref Guid iid, out nint ppv)
    {
        ppv = 0;
        if (iid != InteropId) return CustomQueryInterfaceResult.NotHandled;
        ppv = (nint)ComInterfaceMarshaller<IGraphicsEffectD2D1Interop>.ConvertToUnmanaged(_interop ??= new D2DInterop(this));
        return ppv == 0 ? CustomQueryInterfaceResult.Failed : CustomQueryInterfaceResult.Handled;
    }

    public string Name { get; set; } = "";

    protected abstract Guid Id { get; }
    protected abstract object[] Properties();
    protected virtual IGraphicsEffectSource[] Sources => [];

    public int GetEffectId(out Guid id) { id = Id; return S_OK; }

    // Nothing is animated: a change makes a new effect.
    public int GetNamedPropertyMapping(string name, out uint index, out int mapping)
    {
        index = 0; mapping = 0;
        return E_INVALIDARG;
    }

    public int GetPropertyCount(out uint count) { count = (uint)Properties().Length; return S_OK; }

    public int GetProperty(uint index, out nint value)
    {
        value = 0;
        var all = Properties();
        if (index >= all.Length) return E_BOUNDS;
        try
        {
            object boxed = all[index] switch
            {
                float f => Windows.Foundation.PropertyValue.CreateSingle(f),
                uint u => Windows.Foundation.PropertyValue.CreateUInt32(u),
                bool b => Windows.Foundation.PropertyValue.CreateBoolean(b),
                float[] a => Windows.Foundation.PropertyValue.CreateSingleArray(a),
                _ => throw new ArgumentException("Not a Direct2D property"),
            };
            nint inspectable = WinRT.MarshalInspectable<object>.FromManaged(boxed);
            try { return Marshal.QueryInterface(inspectable, in IPropertyValueId, out value); }
            finally { Marshal.Release(inspectable); }
        }
        catch (Exception e) { return e.HResult; }
    }

    public int GetSource(uint index, out nint source)
    {
        source = 0;
        var all = Sources;
        if (index >= all.Length) return E_BOUNDS;
        try { source = WinRT.MarshalInterface<IGraphicsEffectSource>.FromManaged(all[index]); return S_OK; }
        catch (Exception e) { return e.HResult; }
    }

    public int GetSourceCount(out uint count) { count = (uint)Sources.Length; return S_OK; }
}

internal sealed partial class GaussianBlurEffect(IGraphicsEffectSource source, float deviation) : D2DEffect
{
    protected override Guid Id => new("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");
    // Standard deviation; optimization: balanced; border: hard, so the edges don't darken.
    protected override object[] Properties() => [deviation, 1u, 1u];
    protected override IGraphicsEffectSource[] Sources => [source];
}

internal sealed partial class ColorMatrixEffect(IGraphicsEffectSource source, float[] matrix) : D2DEffect
{
    protected override Guid Id => new("921F03D6-641C-47DF-852D-B4BB6153AE11");
    // The 5×4 matrix; alpha: premultiplied; clamp what comes out to 0..1.
    protected override object[] Properties() => [matrix, 1u, true];
    protected override IGraphicsEffectSource[] Sources => [source];
}

internal sealed partial class FloodEffect(Windows.UI.Color colour) : D2DEffect
{
    protected override Guid Id => new("61C23C20-AE69-4D8E-94CF-50078DF638F2");
    // Straight (not premultiplied) red, green, blue and alpha, 0..1.
    protected override object[] Properties() => [new[] { colour.R / 255f, colour.G / 255f, colour.B / 255f, colour.A / 255f }];
}

internal sealed partial class CompositeEffect(IGraphicsEffectSource under, IGraphicsEffectSource over) : D2DEffect
{
    protected override Guid Id => new("48FC9F51-F6AC-48F1-8B58-3B28AC46F76D");
    // Source over: the second input over the first.
    protected override object[] Properties() => [0u];
    protected override IGraphicsEffectSource[] Sources => [under, over];
}
