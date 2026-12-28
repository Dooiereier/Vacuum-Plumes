// The burning ball round the engines of a craft that brakes into the wind, and (FIRE_RING) the ring where the exhausts
// of two craft meet (Design-colliding-plumes.md). Pass 0 marches it into a small texture just before a camera draws
// (PlumeFire.cs), pass 1 shows that in the scene.
Shader "VacuumPlumes/Fire"
{
    Properties
    {
        _EddyNoise ("Noise", 3D) = "gray" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _LightLimit ("Light limit (0 none)", Float) = 0.4
    }

    CGINCLUDE
        #include "UnityCG.cginc"
        sampler3D _EddyNoise;
        float4 _Color;
        float _LightLimit;
        sampler2D _FireLow;      // the ball: its colour, and how much it hides; the ring: its light
        sampler2D _FireAway;     // x: how far beyond the middle that is, times how much of it
        float4 _FireLow_TexelSize;
        float4 _FireEye;         // the camera while filling, w: 1 while filling
        float4 _Mid;             // its middle, w: its radius (m)
        float4 _Axis, _E1, _E2;  // the way the wind blows, and across
        float _Flow;             // how far the billows have moved
        float _Bumps;            // hot spots around the ball
        float _Grow;             // the ball's size, 0 to 1
        float _Glow;             // the ball: how much of it is there; the ring: how much light
        float _Out;              // how far it is torn apart
        float _Green;            // the green flash as it lights
        float _Seed;
        float _Bend;             // the ring: how far it is bent back
        float _Arc;              // the ring: 1 for only the side _E2 points to
        float4 _PlumeRange;      // as in PlumeVolume.shader: this camera's stretch of view depth
        float4 _PlumeTint;

        #define REACH 1.75       // the ball ends here (its radii); PlumeFire.cs draws a box this large

        float4 N(float3 p) { return tex3Dlod(_EddyNoise, float4(p + _Seed, 0.0)); }

        // Folded into round billows; the fold itself rounded off, or it shows as a dark crease.
        float Fold(float n) { n = 2.0 * n - 1.0; return sqrt(n * n + 0.03) * 1.6 - 0.52; }

        // How deep in the fire a place is (above 0: burning), x along the wind; knot: how close to a jet's hot middle.
        float Fire(float3 p, out float knot)
        {
            float r = length(p.yz);
            float2 dir = p.yz / max(r, 1e-3);
            float back = saturate(p.x + 0.1);
            float turn = _Bumps * atan2(dir.y, dir.x);
            float lobe = cos(turn);

            // A ring where the exhaust turns round, open in the middle, blown back into tongues.
            float ring = 0.56 + 0.04 * lobe + 0.10 * back;
            float2 c = float2((p.x + 0.12) / (p.x > -0.12 ? 0.50 : 0.36), (r - ring) / (0.40 + 0.03 * lobe));
            float base = 1.0 - length(c);

            // Billows carried back by the wind, stretched along it where it tears them off.
            float3 q = float3(p.x * lerp(0.75, 0.4, back) - _Flow, p.yz);
            float4 a = N(q * 0.42);
            float4 b = N(q * 1.05 + (a.xyz - 0.5) * 0.22);
            float torn = 0.60 + 0.55 * back;

            // The jets' hot middles: roughly even round the ring, wandering and flaring up with the billows.
            float hot = 1.0 - cos(turn + 5.0 * (a.y - 0.5));
            knot = saturate(1.0 - length(float3((p.x + 0.16) / 0.30, (r - 0.50 - 0.35 * (a.z - 0.5)) / 0.21, 0.7 * hot))) * smoothstep(0.30, 0.62, b.y);
            float billow = Fold(a.w);
            float fine = Fold(b.w);
            return base - _Out + torn * (1.1 * (a.x - 0.5) + 0.32 * billow + 0.5 * (b.x - 0.5) + 0.30 * fine);
        }

        // From the dark red edge through orange and yellow to white.
        float3 Heat(float h)
        {
            float3 red = float3(0.55, 0.07, 0.015), orange = float3(1.6, 0.38, 0.04), yellow = float3(3.0, 1.75, 0.25), white = float3(6.0, 5.6, 3.8);
            float3 col = lerp(red, orange, smoothstep(0.0, 0.20, h));
            col = lerp(col, yellow, smoothstep(0.20, 0.50, h));
            return lerp(col, white, smoothstep(0.62, 1.05, h));
        }

        struct appdata { float4 vertex : POSITION; };
        struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float4 screen : TEXCOORD1; };

        v2f vert(appdata v)
        {
            v2f o;
            o.pos = UnityObjectToClipPos(v.vertex);
            o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
            o.screen = ComputeScreenPos(o.pos);
            return o;
        }

        // The line of sight in radii: closest to the middle at o (along the axis and across), direction d; t from there. Returns
        // whether it meets a sphere this large (squared) in this camera's stretch of view depth, and from where to where.
        bool Line(float3 rd, float size, out float3 o, out float3 d, out float t0, out float t1, out float eye)
        {
            float3 rel = (_FireEye.xyz - _Mid.xyz) / _Mid.w;
            eye = -dot(rel, rd);
            float3 c = rel + rd * eye;
            float miss = dot(c, c);
            float half_ = sqrt(max(size - miss, 0.0));
            o = float3(dot(c, _Axis.xyz), dot(c, _E1.xyz), dot(c, _E2.xyz));
            d = float3(dot(rd, _Axis.xyz), dot(rd, _E1.xyz), dot(rd, _E2.xyz));
            float along = max(dot(rd, -UNITY_MATRIX_V[2].xyz), 1e-4) * _Mid.w;
            t0 = max(max(-half_, -eye), _PlumeRange.x / along - eye);
            t1 = min(half_, _PlumeRange.y / along - eye);
            return miss < size && t1 > t0;
        }

        // Four evenly spread offsets in each two by two pixels, which showing it averages.
        float Jitter(float2 pixel)
        {
            float2 odd = fmod(floor(pixel), 2.0);
            return 0.25 * (2.0 * odd.x + 3.0 * odd.y - 4.0 * odd.x * odd.y);
        }

        // Light and how much it hides; far: at which distance (radii, from the point closest to the middle), times that.
        float4 March(float3 rd, float jitter, out float beyond)
        {
            float3 o, d;
            float t, end, eye;
            beyond = 0.0;
            float reach = REACH * _Grow;
            if (!Line(rd, reach * reach, o, d, t, end, eye)) return 0.0;
            float3 light = 0.0;
            float left = 1.0;

            // Where the air is almost too thin for it: a thin, red fire (EntryFire tears it apart as well).
            float weak = 1.0 - _Glow;
            float dense = 8.0 * lerp(0.06, 1.0, _Glow * _Glow);
            t += jitter * 0.06;
            for (int i = 0; i < 64 && t < end && left > 0.02; i++)
            {
                float knot;
                float3 q = (o + d * t) / _Grow;
                float f = Fire(q, knot);
                float dt = clamp(-0.45 * f, 0.055, 0.35);
                if (f > 0.0)
                {
                    float thick = dense * smoothstep(0.0, 0.40, f) * dt;
                    float hide = 1.0 - exp(-thick);
                    float3 col = Heat(1.05 * f - 0.22 * smoothstep(0.70, 1.15, length(q.yz)) - 0.20 * saturate(q.x) + 1.3 * knot * saturate(4.0 * f) * _Glow - 0.35 * weak);
                    col = lerp(col, dot(col, 0.33) * float3(0.25, 1.0, 0.45), _Green);
                    light += left * hide * col;
                    beyond += left * hide * t;
                    left *= 1.0 - hide;
                }
                t += dt;
            }
            return float4(light, 1.0 - left);
        }

        #ifdef FIRE_RING
        // The ring where two exhausts meet: the ball's billows in a thin bent sheet, open in the middle. In ring radii.
        float Veil(float3 p, float sheet, float r)
        {
            float3 q = float3(0.8 * p.x - _Flow, p.yz * pow(max(r, 0.05), -0.45));
            float4 a = N(q * 0.42);
            float4 b = N(q * 1.05 + (a.xyz - 0.5) * 0.30);

            // Pushed out of the sheet by the billows, so its edge is lumpy from the side too.
            float u = r - 0.98 - 0.45 * (a.x - 0.5) - 0.16 * (b.y - 0.5);
            float thick = 0.09 + 0.20 * saturate(u + 0.1);
            float across = (sheet - 0.35 * (a.z - 0.5) * saturate(u + 0.25)) / thick;
            float band = u < 0.0 ? exp(-u * u / 0.008) : exp(-u / (0.10 + 0.50 * a.x * a.x + 0.35 * a.w * a.w));
            float puff = 0.45 + 1.9 * (a.y - 0.5) + 0.40 * Fold(a.w) + 0.45 * (b.x - 0.5) + 0.32 * Fold(b.w);
            float half_ = lerp(1.0, smoothstep(-0.35, 0.65, p.z / max(r, 1e-3)), _Arc);
            float dense = smoothstep(_Out, _Out + 0.75, puff);
            return band * dense * exp(-across * across) * half_ * smoothstep(2.25, 1.2, r) / thick;
        }

        float4 MarchRing(float3 rd, float jitter, out float beyond)
        {
            float3 o, d;
            float t, end, eye;
            beyond = 0.0;
            // As far as the bent sheet reaches at its rim (2.2 radii out); PlumeFire.RingReach.
            if (!Line(rd, 5.7 + 24.0 * _Bend * _Bend, o, d, t, end, eye)) return 0.0;
            t += 0.03 * jitter;
            float sum = 0.0;
            for (int i = 0; i < 80 && t < end; i++)
            {
                float3 p = o + d * t;
                float rr = dot(p.yz, p.yz), slope = 2.0 * _Bend;
                float sheet = (p.x - _Bend * rr) / sqrt(1.0 + slope * slope * rr);
                float dt = clamp(0.5 * (abs(sheet) - 0.25), 0.045, 0.4);
                if (abs(sheet) < 0.55 && rr > 0.35 && rr < 4.8)
                {
                    float light = Veil(p, sheet, sqrt(rr)) * dt;
                    sum += light;
                    beyond += light * t;
                }
                t += dt;
            }
            beyond *= _Glow;
            return float4((sum * _Glow).xxx, 0.0);
        }
        #endif

        void fill(v2f i, out float4 low : SV_Target0, out float4 away : SV_Target1)
        {
            float3 rd = normalize(i.world - _FireEye.xyz);
            float beyond;
            #ifdef FIRE_RING
            low = MarchRing(rd, Jitter(i.pos.xy), beyond);
            float much = low.x;
            #else
            low = March(rd, Jitter(i.pos.xy), beyond);
            float much = low.a;
            #endif

            // From the middle on, along the view.
            float3 rel = (_FireEye.xyz - _Mid.xyz) / _Mid.w;
            float3 forward = -UNITY_MATRIX_V[2].xyz;
            float closest = dot(rel - rd * dot(rel, rd), forward);
            away = float4(closest * much + dot(rd, forward) * beyond, 0.0, 0.0, 0.0);
        }

        // Exactly the mean of two by two pixels, softly (as PlumeVolume.shader's LowSmooth).
        float4 Smooth(sampler2D from, float2 uv)
        {
            float2 h = 0.5 * _FireLow_TexelSize.xy;
            return 0.25 * (tex2Dlod(from, float4(uv - h, 0.0, 0.0)) + tex2Dlod(from, float4(uv + h, 0.0, 0.0))
                + tex2Dlod(from, float4(uv + float2(h.x, -h.y), 0.0, 0.0)) + tex2Dlod(from, float4(uv + float2(-h.x, h.y), 0.0, 0.0)));
        }

        float4 show(v2f i, out float depth : SV_Depth) : SV_Target
        {
            depth = saturate(i.pos.z);
            float2 uv = i.screen.xy / max(i.screen.w, 1e-6);
            float4 low = Smooth(_FireLow, uv);
            #ifdef FIRE_RING
            float much = low.x;
            #else
            float much = low.a;
            #endif
            if (much < 1e-4 || _PlumeRange.y <= _PlumeRange.x) discard;
            float mid = dot(_Mid.xyz - _WorldSpaceCameraPos, -UNITY_MATRIX_V[2].xyz);
            float at = mid + Smooth(_FireAway, uv).x / much * _Mid.w;
            float2 zw = float2(UNITY_MATRIX_P[2][2] * -at + UNITY_MATRIX_P[2][3], UNITY_MATRIX_P[3][2] * -at + UNITY_MATRIX_P[3][3]);
            depth = saturate(zw.x / max(zw.y, 1e-6));
            #ifdef FIRE_RING
            float light = _LightLimit > 0.0 ? _LightLimit * (1.0 - exp(-much / _LightLimit)) : much;
            return float4(_Color.rgb * _PlumeTint.rgb * light, 0.0);
            #else
            return smoothstep(0.0, 0.3, _Glow) * float4(low.rgb * _PlumeTint.rgb, low.a);
            #endif
        }
    ENDCG

    SubShader
    {
        // After the plumes: the ball hides their light behind it.
        Tags { "Queue" = "Transparent+1" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        // Never drawn by a camera itself (its own tag). The box's far sides: also with the camera inside it.
        Pass
        {
            Tags { "LightMode" = "PlumeFill" }
            Blend One Zero
            ZWrite Off
            ZTest Always
            ZClip False
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fill
            #pragma multi_compile_local _ FIRE_RING
            #pragma target 3.5
            ENDCG
        }

        Pass
        {
            Blend One OneMinusSrcAlpha, Zero One
            ZWrite Off
            ZTest LEqual
            ZClip False
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment show
            #pragma multi_compile_local _ FIRE_RING
            #pragma target 3.5
            ENDCG
        }
    }
}
