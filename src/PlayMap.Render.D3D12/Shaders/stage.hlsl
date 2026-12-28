// The stage: a surface's mesh from a camera (a projector, a viewpoint, the editor's eye) and its light (ShaderLibrary.cs, "stage").

#include "Common.hlsli"

#if defined(PM_PROGRAM_stage)
struct StageIn
{
    float3 pos : ATTR0;
    float3 normal : ATTR1;
    float2 uv : ATTR2;
};

struct StageOut
{
    float4 pos : SV_Position;
    float3 world : TEXCOORD0;
    float3 normal : TEXCOORD1;
    float2 uv : TEXCOORD2;
    float4 proj : TEXCOORD3;
};

StageOut StageVS(StageIn v)
{
    float4 w = mul(float4(v.pos, 1.0), uModel);
    StageOut o;
    o.world = w.xyz;
    o.normal = mul(uNormalMat, v.normal);
    o.uv = v.uv;
    o.proj = mul(w, uProjector);
    o.pos = PmClip(mul(w, uViewProj));
    return o;
}

float3 SampleRegion(float2 uv)
{
    float2 tc = uRegion.xy + uv * uRegion.zw;
    if (any(tc < 0.0) || any(tc > 1.0))
        return (float3)0.0;
    return PmSample(SLOT_uSource, tc).rgb;
}

float3 Sweep(StageOut i)
{
    int axis = int(uParams.x + 0.5);
    float3 centre = (uBoundsMin + uBoundsMax) * 0.5;
    float p;
    float lo;
    float hi;
    if (axis == 3)
    {
        p = length(i.world - centre);
        lo = 0.0;
        hi = length(uBoundsMax - centre);
    }
    else
    {
        float3 d = axis == 0 ? float3(1.0, 0.0, 0.0) : axis == 1 ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0);
        p = dot(i.world, d);
        lo = dot(uBoundsMin, d);
        hi = dot(uBoundsMax, d);
    }
    float width = max(uParams.z, 1e-4);
    float travel = (hi - lo) + 2.0 * width;
    float s = lo - width + PmMod(uTime * uParams.y, max(travel, 1e-4));
    float band = 1.0 - smoothstep(0.0, width * 0.5, abs(p - s));
    return lerp(uColorB.rgb, uColorA.rgb, band);
}

float3 Outline(StageOut i)
{
    float width = max(uParams.x, 1e-4);
    float edgeDist = min(min(i.uv.x, 1.0 - i.uv.x), min(i.uv.y, 1.0 - i.uv.y));
    float border = 1.0 - smoothstep(0.0, width, edgeDist);
    float3 n = normalize(i.normal);
    float fold = smoothstep(0.15, 0.6, length(fwidth(n)) * 4.0);
    float e = max(border, fold);
    float pulse = uParams.y > 0.0 ? 0.65 + 0.35 * sin(6.2831853 * uParams.y * uTime) : 1.0;
    return uColorA.rgb * e * pulse;
}

float3 Relight(StageOut i)
{
    float a = uTime * uParams.x / 60.0 * 6.2831853;
    float el = clamp(uParams.y, -1.0, 1.0) * 1.5707963;
    float3 l = normalize(float3(cos(a) * cos(el), sin(el), sin(a) * cos(el)));
    float lambert = max(dot(normalize(i.normal), l), 0.0);
    return uColorA.rgb * (uParams.z + (1.0 - uParams.z) * lambert);
}

float3 Tint(StageOut i)
{
    float3 n = normalize(i.normal);
    float3 v = normalize(uEye - i.world);
    float shade = 0.35 + 0.65 * abs(dot(n, v));
    return lerp(uColorA.rgb * shade, uColorB.rgb, uColorB.a);
}

// The way a face looks, from the face itself and not from its corners, which a drawing may share between faces.
float3 Facing(StageOut i)
{
    float3 n = cross(ddx(i.world), ddy(i.world));
    float size = length(n);
    n = size > 0.0 ? n / size : float3(0.0, 1.0, 0.0);
    return dot(n, uEye - i.world) < 0.0 ? -n : n;
}

// The light of a still: from the front, above and a little to one side, and a weak one from the other side. It is less with every
// metre behind the front of what is framed (uParams: that front's direction in x and z, how far along it, and how deep the frame
// is), and little of it goes past the frame's back, so what the stage stands before is darker than the stage.
float3 Still(StageOut i)
{
    float3 front = float3(uParams.x, 0.0, uParams.y);
    float3 key = front * 0.55 + float3(0.0, 0.75, 0.0) + float3(-uParams.y, 0.0, uParams.x) * 0.36;
    float3 n = Facing(i);
    float shade = 0.55 + 1.25 * max(dot(n, key), 0.0) + 0.25 * max(dot(n, float3(uParams.y, 0.0, -uParams.x)), 0.0);
    float behind = max(uParams.z - dot(i.world, front), 0.0);
    float depth = (0.42 + 0.58 * exp(-behind * 2.55 / max(uParams.w, 4.0))) * (0.3 + 0.7 * exp(-max(behind - uParams.w, 0.0) * 1.2));
    float up = clamp((i.world.y - uBoundsMin.y) / max(uBoundsMax.y - uBoundsMin.y, 0.001), 0.0, 1.0);
    float3 lit = uColorA.rgb * shade * depth * lerp(0.92, 1.0, up);
    // Past 0.6 it grows less and less, and the most light there is, 1.8, is white: the sides of a white piece stay apart.
    float3 over = clamp((lit - 0.6) / 1.2, 0.0, 1.0);
    return min(lit, 0.6) + 0.4 * over * (2.0 - over);
}

// The floor of a still, gone into the background uParams.x metres beside what is framed.
float3 Ground(StageOut i)
{
    float2 beside = abs(i.world.xz - (uBoundsMin.xz + uBoundsMax.xz) * 0.5) - (uBoundsMax.xz - uBoundsMin.xz) * 0.5;
    float off = length(max(beside, (float2)0.0));
    float left = 1.0 - smoothstep(0.0, uParams.x, off);
    return lerp(uColorB.rgb, uColorA.rgb, left);
}

// How far a still's face is from the eye, for the alpha: 1 to 254 of 255 over the depth of what is framed, seen from the eye.
float Away(StageOut i)
{
    float3 centre = (uBoundsMin + uBoundsMax) * 0.5;
    float reach = max(length(uBoundsMax - uBoundsMin), 0.001);
    return 0.004 + 0.992 * clamp(0.5 + (length(i.world - uEye) - length(centre - uEye)) / reach, 0.0, 1.0);
}

float AwayAt(int2 p)
{
    return PmLoad(SLOT_uSource, clamp(p, (int2)0, PmSize(SLOT_uSource) - 1)).a;
}

// How much nearer the texel one step off is than a face that slopes here, or there, takes it: a step from one thing to another.
float Nearer(float here, int2 p, int2 off)
{
    float next = AwayAt(p + off);
    float last = AwayAt(p - off);
    float past = AwayAt(p + 2 * off);
    return here - next - max(last < 1.0 ? last - here : 0.0, max(next - past, 0.0));
}

// The mean of the uParams.x by uParams.x texels a pixel stands for, those of the stage darker beside what stands in front of them.
// Two steps of 255 hold what rounding makes of an even slope; from there to five the line comes in, so it breaks nowhere.
float3 Lined(StageOut i)
{
    int n = int(uParams.x + 0.5);
    float3 sum = (float3)0.0;
    for (int k = 0; k < n * n; k++)
    {
        int2 p = int2(i.pos.xy) * n + int2(k % n, k / n);
        float4 t = PmLoad(SLOT_uSource, p);
        if (t.a < 1.0)
        {
            float across = max(Nearer(t.a, p, int2(n, 0)), Nearer(t.a, p, int2(-n, 0)));
            float down = max(Nearer(t.a, p, int2(0, n)), Nearer(t.a, p, int2(0, -n)));
            t.rgb *= lerp(1.0, uParams.y, smoothstep(0.0079, 0.0196, max(across, down)));
        }
        sum += t.rgb;
    }
    return sum / float(n * n);
}

// A surface's light by mode — 0 a texture through the UVs (uRegion = offset, scale), 1 projected from a viewpoint, 2 the sweep, 3
// the outline, 4 the relight, 5 the editor's tint, 6 a flat colour, 7 a still's light, 8 the floor under it — then the surface mask
// (UV space) and the opacity. 9 is no surface: it brings a still down to its size and lines what stands before something. The
// alpha is how far a still's stage is, and 1 of all else.
float4 StagePS(StageOut i) : SV_Target
{
    float3 c;
    float far = 1.0;
    if (uMode == 0)
    {
        c = SampleRegion(i.uv);
    }
    else if (uMode == 1)
    {
        if (i.proj.w <= 0.0)
        {
            c = (float3)0.0;
        }
        else
        {
            float2 ndc = i.proj.xy / i.proj.w;
            c = SampleRegion(float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5));
        }
    }
    else if (uMode == 2)
    {
        c = Sweep(i);
    }
    else if (uMode == 3)
    {
        c = Outline(i);
    }
    else if (uMode == 4)
    {
        c = Relight(i);
    }
    else if (uMode == 5)
    {
        c = Tint(i);
    }
    else if (uMode == 7)
    {
        c = Still(i);
        far = Away(i);
    }
    else if (uMode == 8)
    {
        c = Ground(i);
    }
    else if (uMode == 9)
    {
        c = Lined(i);
    }
    else
    {
        c = uColorA.rgb;
    }
    float m = uHasMask == 1 ? PmSample(SLOT_uMask, i.uv).r : 1.0;
    return float4(c * m * uOpacity, far);
}
#endif
