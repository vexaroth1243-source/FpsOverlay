using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace FpsOverlay;

/// <summary>
/// "Sıvı cam": arkadaki görüntüyü cam panellerin kenarında büken, renkleri hafifçe ayıran (dispersiyon)
/// ve kenarda ışık çizgisi bırakan ekran kartı efekti. En çok 4 yuvarlatılmış dikdörtgen (panel) cam olur;
/// panellerin dışında görüntü olduğu gibi kalır.
///
/// WPF yalnızca derlenmiş gölgelendirici kabul eder; burada HLSL kaynağı çalışırken Windows'un
/// d3dcompiler_47.dll dosyasıyla derlenir. Derleme olmazsa <see cref="Available"/> false olur ve
/// <see cref="Error"/> nedeni verir; uygulama eski arka plana döner.
/// </summary>
public sealed class LiquidGlassEffect : ShaderEffect
{
    // HLSL (yalnızca ASCII). Sabitler: c0-c3 paneller (x, y, genislik, yukseklik; DIP), c4 katman boyutu,
    // c5 (kose yaricapi, kenar genisligi, kirilma gucu, dispersiyon), c6 (renk tonu rgb, ton miktari),
    // c7 (yakinlastirma, kenar isigi, bugu), c8 (fare isigi: x, y, yaricap, siddet).
    private const string Source = @"
sampler2D input : register(s0);
float4 R0 : register(c0);
float4 R1 : register(c1);
float4 R2 : register(c2);
float4 R3 : register(c3);
float2 Size : register(c4);
float4 Params : register(c5);
float4 Tint : register(c6);
float4 Extra : register(c7);
float4 Light : register(c8);

float3 S(float2 u)
{
    // tex2Dlod: dal (if) icinde turev gerektirmez (tex2D burada X3528 hatasi verir)
    return tex2Dlod(input, float4(saturate(u), 0.0, 0.0)).rgb;
}

float Sdf(float2 p, float4 r, float rad, out float2 n)
{
    float2 hs = r.zw * 0.5;
    rad = min(rad, min(hs.x, hs.y));
    float2 c = r.xy + hs;
    float2 dp = p - c;
    float2 q = abs(dp) - (hs - rad);
    float2 mq = max(q, float2(0.0, 0.0));
    float outside = length(mq);
    float d = outside + min(max(q.x, q.y), 0.0) - rad;
    float2 gcorner = mq / max(outside, 0.0001);
    float2 gside = (q.x > q.y) ? float2(1.0, 0.0) : float2(0.0, 1.0);
    float2 g = (outside > 0.0) ? gcorner : gside;
    float2 sg = step(float2(0.0, 0.0), dp) * 2.0 - 1.0;
    n = g * sg;
    return d;
}

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 p = uv * Size;
    float4 orig = tex2D(input, uv);

    float2 n0, n1, n2, n3;
    float d0 = Sdf(p, R0, Params.x, n0);
    float d1 = Sdf(p, R1, Params.x, n1);
    float d2 = Sdf(p, R2, Params.x, n2);
    float d3 = Sdf(p, R3, Params.x, n3);

    float d = d0;
    float2 n = n0;
    float4 rs = R0;
    if (d1 < d) { d = d1; n = n1; rs = R1; }
    if (d2 < d) { d = d2; n = n2; rs = R2; }
    if (d3 < d) { d = d3; n = n3; rs = R3; }

    // Panel disinda hicbir sey hesaplama: masaustu oldugu gibi kalir (GPU yukunu cok azaltir)
    [branch] if (d > 0.75) { return float4(orig.rgb, 1.0); }

    float inside = saturate(0.5 - d);
    float depth = saturate(-d / Params.y);
    float edge = 1.0 - depth;
    float bend = edge * edge;
    float2 c = rs.xy + rs.zw * 0.5;

    // Kalin cam kenari (squircle profili): kenara dogru kirilma hizla artar, yeterince gucluyse
    // goruntu kenarda ters donerek katlanir (gercek cam gibi). Ornekleme noktasi ice dogru kayar.
    float prof = 1.0 - pow(saturate(1.0 - edge * edge * edge), 0.3333);
    float2 off = -n * (prof * Params.z) - (p - c) * Extra.x;

    // Renk ayrisimi kenarda daha belirgin
    float k = Params.w * (0.35 + 1.65 * edge);
    float2 uvr = saturate((p + off * (1.0 - k)) / Size);
    float2 uvg = saturate((p + off) / Size);
    float2 uvb = saturate((p + off * (1.0 + k)) / Size);
    float3 col = float3(tex2D(input, uvr).r, tex2D(input, uvg).g, tex2D(input, uvb).b);

    // Bugu: kirilmis noktanin cevresinden 13 ornek ortalanir (gercek bulaniklik)
    [branch] if (Extra.z > 0.01)
    {
        float2 ru = (1.5 + Extra.z * 10.5) / Size;
        float3 acc = col;
        acc += S(uvg + float2(ru.x, 0.0));
        acc += S(uvg - float2(ru.x, 0.0));
        acc += S(uvg + float2(0.0, ru.y));
        acc += S(uvg - float2(0.0, ru.y));
        acc += S(uvg + ru * 0.7071);
        acc += S(uvg - ru * 0.7071);
        acc += S(uvg + float2(ru.x, -ru.y) * 0.7071);
        acc += S(uvg + float2(-ru.x, ru.y) * 0.7071);
        acc += S(uvg + float2(ru.x, 0.0) * 0.5);
        acc += S(uvg - float2(ru.x, 0.0) * 0.5);
        acc += S(uvg + float2(0.0, ru.y) * 0.5);
        acc += S(uvg - float2(0.0, ru.y) * 0.5);
        col = lerp(col, acc / 13.0, saturate(Extra.z * 4.0));
    }

    col = lerp(col, Tint.rgb, Tint.a);

    float topGlow = saturate(1.0 - (p.y - rs.y) / max(rs.w, 1.0));
    col += topGlow * topGlow * 0.035;
    col += bend * bend * 0.05;

    float rimMask = saturate(1.0 + d / 2.5) * inside;
    float bevel = saturate(1.0 - abs(d + 3.0) / 2.0) * 0.5 * Extra.y;     // kenarin hemen icinde ince parlak cizgi
    col += bevel * (0.35 + 0.65 * saturate(dot(n, float2(-0.7071, -0.7071)) * 0.5 + 0.5));
    float lit = dot(n, float2(-0.7071, -0.7071));
    float spec = rimMask * (saturate(lit) * Extra.y + saturate(-lit) * Extra.y * 0.35 + 0.12);
    col += spec;

    // Fareyi izleyen yumusak isik: kenarlarda ve cam yuzeyde parlar
    [branch] if (Light.w > 0.001)
    {
        float2 dm = p - Light.xy;
        float g = exp(-dot(dm, dm) / max(Light.z * Light.z, 1.0));
        col += g * Light.w * (0.08 + 0.5 * edge + 0.4 * rimMask);
    }

    float3 outc = lerp(orig.rgb, col, inside);
    return float4(outc, 1.0);
}";

    private static readonly PixelShader? Shader = CreateShader();

    /// <summary>Efekt bu bilgisayarda kullanılabilir mi (ps_3_0 desteği ve başarılı derleme).</summary>
    public static bool Available => Shader != null;

    /// <summary>Kullanılamıyorsa nedeni (ayarlarda gösterilir).</summary>
    public static string? Error { get; private set; }

    private static PixelShader? CreateShader()
    {
        try
        {
            if (!RenderCapability.IsPixelShaderVersionSupported(3, 0))
            {
                Error = "ekran kartı ya da sürücü ps_3_0 gölgelendiriciyi desteklemiyor";
                return null;
            }

            byte[] code = ShaderCompiler.Compile(Source, "main", "ps_3_0");
            var ps = new PixelShader();
            ps.SetStreamSource(new MemoryStream(code));
            return ps;
        }
        catch (Exception ex)
        {
            Error = ex.Message.Trim();
            try
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "fpsoverlay-sivi-cam-hata.txt"), ex.ToString());
            }
            catch { /* günlük yazılamasa da olur */ }
            return null;
        }
    }

    // ---------- Bağımlılık özellikleri (gölgelendirici sabitleri) ----------
    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(LiquidGlassEffect), 0);

    public static readonly DependencyProperty Rect0Property = Reg(nameof(Rect0), 0, new Point4D(0, 0, 0, 0));
    public static readonly DependencyProperty Rect1Property = Reg(nameof(Rect1), 1, new Point4D(0, 0, 0, 0));
    public static readonly DependencyProperty Rect2Property = Reg(nameof(Rect2), 2, new Point4D(0, 0, 0, 0));
    public static readonly DependencyProperty Rect3Property = Reg(nameof(Rect3), 3, new Point4D(0, 0, 0, 0));
    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register(nameof(Size), typeof(Point), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(new Point(1, 1), PixelShaderConstantCallback(4)));
    public static readonly DependencyProperty ParamsProperty = Reg(nameof(Params), 5, new Point4D(26, 72, 44, 0.14));
    public static readonly DependencyProperty TintProperty = Reg(nameof(Tint), 6, new Point4D(0.035, 0.03, 0.11, 0.4));
    public static readonly DependencyProperty ExtraProperty = Reg(nameof(Extra), 7, new Point4D(0.03, 0.85, 0, 0));
    public static readonly DependencyProperty LightProperty = Reg(nameof(Light), 8, new Point4D(0, 0, 150, 0));

    private static DependencyProperty Reg(string name, int register, Point4D def) =>
        DependencyProperty.Register(name, typeof(Point4D), typeof(LiquidGlassEffect),
            new UIPropertyMetadata(def, PixelShaderConstantCallback(register)));

    public LiquidGlassEffect()
    {
        if (Shader != null) PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(Rect0Property);
        UpdateShaderValue(Rect1Property);
        UpdateShaderValue(Rect2Property);
        UpdateShaderValue(Rect3Property);
        UpdateShaderValue(SizeProperty);
        UpdateShaderValue(ParamsProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(ExtraProperty);
        UpdateShaderValue(LightProperty);
    }

    public Brush Input
    {
        get => (Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    /// <summary>Cam panellerin konumu ve boyutu: X, Y, Z = genişlik, W = yükseklik (DIP).</summary>
    public Point4D Rect0 { get => (Point4D)GetValue(Rect0Property); set => SetValue(Rect0Property, value); }
    public Point4D Rect1 { get => (Point4D)GetValue(Rect1Property); set => SetValue(Rect1Property, value); }
    public Point4D Rect2 { get => (Point4D)GetValue(Rect2Property); set => SetValue(Rect2Property, value); }
    public Point4D Rect3 { get => (Point4D)GetValue(Rect3Property); set => SetValue(Rect3Property, value); }

    /// <summary>Efektin uygulandığı katmanın boyutu (DIP).</summary>
    public Point Size { get => (Point)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>X: köşe yarıçapı, Y: kırılan kenar genişliği, Z: kırılma gücü (px), W: renk ayrışması (0-0,3).</summary>
    public Point4D Params { get => (Point4D)GetValue(ParamsProperty); set => SetValue(ParamsProperty, value); }

    /// <summary>X, Y, Z: cam renk tonu (0-1), W: ton miktarı (0-1).</summary>
    public Point4D Tint { get => (Point4D)GetValue(TintProperty); set => SetValue(TintProperty, value); }

    /// <summary>X, Y: fare konumu (DIP), Z: ışık yarıçapı, W: şiddet (0 = kapalı).</summary>
    public Point4D Light { get => (Point4D)GetValue(LightProperty); set => SetValue(LightProperty, value); }

    /// <summary>X: iç yakınlaştırma, Y: kenar ışığı şiddeti, Z: buğu miktarı (0-1).</summary>
    public Point4D Extra { get => (Point4D)GetValue(ExtraProperty); set => SetValue(ExtraProperty, value); }

    /// <summary>Panelleri (en çok 4) efekte tanıtır.</summary>
    public void SetRects(IReadOnlyList<Point4D> rects)
    {
        Rect0 = rects.Count > 0 ? rects[0] : default;
        Rect1 = rects.Count > 1 ? rects[1] : default;
        Rect2 = rects.Count > 2 ? rects[2] : default;
        Rect3 = rects.Count > 3 ? rects[3] : default;
    }
}

/// <summary>HLSL kaynağını Windows'un d3dcompiler_47.dll dosyasıyla derler (Windows 8.1 ve üstünde hazır gelir).</summary>
internal static class ShaderCompiler
{
    [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3DCompile(
        byte[] srcData, UIntPtr srcDataSize, string? sourceName,
        IntPtr defines, IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entryPoint,
        [MarshalAs(UnmanagedType.LPStr)] string target,
        uint flags1, uint flags2,
        out IntPtr code, out IntPtr errorMsgs);

    // ID3DBlob: 0 QueryInterface, 1 AddRef, 2 Release, 3 GetBufferPointer, 4 GetBufferSize
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr GetPointerFn(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate UIntPtr GetSizeFn(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseFn(IntPtr self);

    private static byte[] ReadBlob(IntPtr blob)
    {
        IntPtr vtbl = Marshal.ReadIntPtr(blob);
        var getPtr = Marshal.GetDelegateForFunctionPointer<GetPointerFn>(Marshal.ReadIntPtr(vtbl, 3 * IntPtr.Size));
        var getSize = Marshal.GetDelegateForFunctionPointer<GetSizeFn>(Marshal.ReadIntPtr(vtbl, 4 * IntPtr.Size));
        IntPtr data = getPtr(blob);
        int size = checked((int)getSize(blob).ToUInt64());
        var bytes = new byte[size];
        Marshal.Copy(data, bytes, 0, size);
        return bytes;
    }

    private static void ReleaseBlob(IntPtr blob)
    {
        if (blob == IntPtr.Zero) return;
        IntPtr vtbl = Marshal.ReadIntPtr(blob);
        var release = Marshal.GetDelegateForFunctionPointer<ReleaseFn>(Marshal.ReadIntPtr(vtbl, 2 * IntPtr.Size));
        release(blob);
    }

    /// <summary>Derlenmiş gölgelendirici baytlarını döndürür; hata olursa derleyicinin mesajıyla istisna fırlatır.</summary>
    public static byte[] Compile(string source, string entry, string target)
    {
        byte[] src = Encoding.ASCII.GetBytes(source);
        IntPtr code = IntPtr.Zero, errors = IntPtr.Zero;
        try
        {
            int hr = D3DCompile(src, (UIntPtr)(uint)src.Length, "liquid", IntPtr.Zero, IntPtr.Zero,
                                entry, target, 0, 0, out code, out errors);
            if (hr < 0 || code == IntPtr.Zero)
            {
                string msg = errors != IntPtr.Zero
                    ? Encoding.ASCII.GetString(ReadBlob(errors)).Trim('\0', '\r', '\n', ' ')
                    : "HRESULT 0x" + hr.ToString("X8");
                throw new InvalidOperationException("HLSL derlenemedi: " + msg);
            }
            return ReadBlob(code);
        }
        finally
        {
            ReleaseBlob(code);
            ReleaseBlob(errors);
        }
    }
}
