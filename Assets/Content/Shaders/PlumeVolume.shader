// An exhaust plume drawn as a soft volume, one march per plume piece (Preview/march_preview.py is
// the reference; keep the two in step). PlumePieces splits a plume's ring chain where it bends and
// writes each piece into four rows of _Table: its rings (centre, radius; direction, light; age,
// release time, roughness, how fast it widens), a table from distance along the piece to ring
// index (log grid), and its constants. Each piece is one box: for each pixel the line of sight is
// cut to the box and marched once, in steps sized to the plume's local width (fine at the nozzle,
// coarse in the wide bell), skipping empty space. The gas: a shell forming the bell's edge, faint
// gas inside, a narrow core near the engine, waves and lumps from a noise texture keyed to the gas
// itself, and domes (gas released together lags behind at the edge). Additive: it only adds light.
Shader "VacuumPlumes/PlumeVolume"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _Noise ("Noise", 3D) = "gray" {}
        _EddyNoise ("Eddies", 3D) = "gray" {}
        _Table ("Plume table", 2D) = "black" {}
        _CoreBrightness ("Core brightness", Float) = 2
        _CoreWidth ("Core width (share of the radius)", Float) = 0.04
        _CoreTime ("Core lasts (s)", Float) = 15
        _NozzlePoint ("Nozzle point brightness", Float) = 1.5
        _ShellBrightness ("Shell brightness", Float) = 1
        _StreakCount ("Streaks around the axis", Float) = 3
        _StreakStrength ("Streak strength", Float) = 0.7
        _ShellThickness ("Shell thickness (share of the radius)", Float) = 0.05
        _InnerGas ("Gas inside the shell", Float) = 0.25
        _Wisps ("Wisps", Float) = 0
        _SoftEdge ("Soft Edge", Float) = 0
        _CloseView ("Close View", Float) = 1
        _LightLimit ("Light limit (0 none)", Float) = 0.4
        _DomeCurve ("Dome radius (multiple of the ring radius, 0 flat)", Float) = 1.94
    }

    CGINCLUDE
            #include "UnityCG.cginc"

            // PlumePieces writes the same layout: eight rows per piece, constants after the index table.
            #define INDEX_SIZE 64.0
            #define CONSTANTS 64.0
            // Step length: this share of the local radius (up to twice that along the axis), at least VIEW_SHARE of the distance from
            // the camera; the last NET_SHARE of the steps always reach the end of the box.
            #define STEP_SHARE 0.6
            #define VIEW_SHARE 0.02
            // (VIEW_SHARE is for a view this wide, 60 degrees: 1 / tan of half of it. Zoomed in, a camera
            // sees as much detail as one that much closer: a tracking camera 100 km away took steps
            // of 2 km, right over the gas near the engine: a grid of dots.)
            #define VIEW_ZOOM 1.7320508
            #define NET_SHARE 0.34
            // ...but never more than this share of the local radius across the plume: from far away
            // VIEW_SHARE alone is wider than the plume near the nozzle, and rays jumped over it.
            #define CROSS_SHARE 0.6
            // Where the plume widens fast (behind the engine), steps close to its shell are this much shorter: looking along the plume, longer ones
            // crossed the curved shell a bit differently for every place they fell: waves around the engine from far away.
            #define SHELL_STEP 0.5
            #define SHELL_NEAR 0.6         // close: up to this many radii from the shell in full, none from twice that
            #define LOBE_STEP 2.2          // radians of a lobe, where the dents are deep
            #define MIN_STEPS 6.0
            #define WISP_GAIN 1.0
            #define WISP_EVEN 4.2          // 1 / the spread of the two noises added up
            #define CLOSE_FROM 15.0        // metres between camera and engine: Close View in full up to here...
            #define CLOSE_UNTIL 5000.0     // ...and nothing of it from here
            // The gas reaches at most this many radii from the axis (PlumePieces.Reach).
            #define REACH 2.2
            #define HARD_STEPS 64
            #ifdef PLUME_EDDIES
            // Looking along a blown-back cloud takes more of its short steps: with 64 the last ones were stretched, which showed as bands.
            #undef HARD_STEPS
            #define HARD_STEPS 100
            #endif
            // The shell and core are thinner than the sample spacing: the march adds up exactly how
            // much of them each line of sight crosses between two samples (Between).
            // Jellyfish shape: its shell, inner gas and core against the plain plume's, the glow around the edge and the cone near the engine.
            #define JELLY_EDGE 1.2
            #define JELLY_THIN 0.65
            #define JELLY_INNER 0.05
            #define JELLY_HALO 0.08
            #define JELLY_CORE 0.2
            #define JELLY_FAN 6.0
            #define SOFT_THICKER 1.6       // Soft Edge: the shell of gas released high up is this many times as thick,
            #define SOFT_MOST 0.5          // but at most this share of the radius: more would be cut off at REACH
            #define SHELL_REF 0.3          // the shell thickness Shell Brightness was set up with
            #define LIMB_CAP 8.0           // at most this many face-on walls per step (an ideal thin shell seen along its own surface adds up without limit)
            #define NOZZLE_POINT_SIZE 0.5  // the bright point at a nozzle is at least this many nozzle radii (inside its opening)...
            #define NOZZLE_POINT_PIXELS 1.5 // ...and pixels across

            float4 _Color;
            sampler3D _Noise;
            sampler2D _Table;
            float4 _Table_TexelSize;
            float _CoreBrightness;
            float _CoreWidth;
            float _CoreTime;
            float _NozzlePoint;
            float _StreakCount;
            float _StreakStrength;
            float _ShellBrightness;
            float _ShellThickness;
            float _SoftEdge;     // how much thicker (softer) the shell of gas released high up is: 0 not, 1 as in pictures
            float _InnerGas;
            float _DomeCurve;
            float _Wisps;        // 0 none, 0.2 as in video of an upper stage
            float _CloseView;    // how much is left with the camera close to the engine; 1: all
            float4 _Engine;      // where the plume's engines are; w: how far around it they sit (m)
            float _EngineGone;   // 1: the plume has no engine any more
            float _LightLimit;   // the brightest the gas gets on screen, however much lies behind each other; 0: no limit

            // Low resolution (PlumeLowRes.cs): before a camera draws, the plume is marched into the
            // small texture _Low; in the scene its box (one around the whole plume) then only shows
            // that texture, with the scene's own full-resolution depth test.
            // _Low holds the light (r), what shows × how much further away than the engine it is (g, in
            // DEPTH_UNIT; from the camera itself, half precision rounded it by 50 m at 100 km: a craft
            // in the gas showed through in specks) and the smoke (b), and a: the light
            // times the colour of the sunlight there (Dusk): the depth test is done where the light comes from, not at the box, whose corners reach far past the gas
            // (a planet's edge inside the box let the plume shine through it).
            #define DEPTH_UNIT 1e5
            #define SHOWN 0.15   // the light on screen per unit of gas crossed
            #define SOFT_LIGHT 1.2      // light in the smoke's shape: about as much as shell, core and inner gas give together
            #define LIGHT_SHARE 0.3     // how much a ring's light counts against its smoke
            float4 _PlumeFill;   // while filling: the texture's width and height, the projection's [1][1], samples ×; else 0
            float4 _PlumeEye;    // while filling: the camera's position
            float _PlumeShow;    // 1: show _Low instead of marching; 2: the bright points at the nozzles
            sampler2D _Low;
            float4 _Low_TexelSize;
            float _LowEven;     // 1: filled with turbulent gas, its sampling pattern averaged out (Plume, jitter)
            sampler2D _FarLow;     // while the near camera shows: what the far camera drew of this plume
            float4 _FarLow_TexelSize;
            float4 _SmokeColour;   // the smoke as lit now (linear); a: the most it can hide
            float4 _HullOrigin;
            // Low sunlight (PlumeDusk.cs). The planet's centre, w: its radius. Towards the sun, w: how strong the colours are. The air: x: depth
            // of a ray that touches the ground, y: height (m) over which that falls, z: how far around its lowest point its air lies.
            float4 _DuskPlanet;
            float4 _DuskSun;
            float4 _DuskAir;
            float4 _HullD;
            float4 _HullE1;
            float4 _HullE2;
            float4 _HullLo;
            float4 _HullHi;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 piece : TEXCOORD0;   // x: the piece's first row in _Table (a bright point: Spot)
                float4 light : TEXCOORD1;   // only for the bright points
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                nointerpolation float row : TEXCOORD2;
                nointerpolation float4 spot : TEXCOORD3;   // a bright point's centre and width
                #ifdef PLUME_CRAFT
                nointerpolation float3 planes : TEXCOORD4;
                nointerpolation float3 reach : TEXCOORD5;
                #endif
            };

            float4 _PlumeRange;
            float4 _PlumeTint;

            #ifdef PLUME_CRAFT
            // Craft in the plume (at most 3): their middles (w: half their width) and half their length as a
            // vector. _Front holds how much shows in front of each; the layers between them are drawn at flat distances (Planes).
            float4 _CraftMid[3];
            float4 _CraftAxis[3];
            float _Crafts;
            float4 _CraftBox;   // around all of them: middle and half its side; the layers in front are only drawn there
            sampler2D _Front;

            // The line of sight through a pixel, from the pixel alone: exactly the same for every box drawn there.
            float3 PixelRay(float2 at)
            {
                float2 ndc = float2(at.x, _ScreenParams.y - at.y) / _ScreenParams.xy * 2.0 - 1.0;
                float3 view = float3((ndc.x + UNITY_MATRIX_P[0][2]) / UNITY_MATRIX_P[0][0], (ndc.y + UNITY_MATRIX_P[1][2]) / UNITY_MATRIX_P[1][1], -1.0);
                return normalize(mul(view, (float3x3)UNITY_MATRIX_V));
            }

            // Whether this line of sight comes near a craft: only there the gas is split.
            bool ByCraft(float3 eye, float3 rd)
            {
                bool by = false;
                for (int i = 0; i < 3; i++)
                {
                    float3 rel = _CraftMid[i].xyz - eye;
                    float along = dot(rel, rd);
                    float size = 1.05 * (length(_CraftAxis[i].xyz) + _CraftMid[i].w);
                    float3 off = rel - rd * max(along, 0.0);
                    by = by || (i < (int)_Crafts && dot(off, off) < size * size);
                }

                return by;
            }

            // The planes' view depths, nearest first (1e30: none), and how far the craft reach either side.
            void Planes(float3 eye, out float3 z, out float3 reach)
            {
                float3 forward = -UNITY_MATRIX_V[2].xyz;
                float2 p[3];
                for (int i = 0; i < 3; i++)
                {
                    p[i] = i < (int)_Crafts ? float2(dot(_CraftMid[i].xyz - eye, forward), abs(dot(_CraftAxis[i].xyz, forward)) + _CraftMid[i].w) : float2(1e30, 0.0);
                }

                float2 swap = p[0]; if (p[1].x < p[0].x) { p[0] = p[1]; p[1] = swap; }
                swap = p[1]; if (p[2].x < p[1].x) { p[1] = p[2]; p[2] = swap; }
                swap = p[0]; if (p[1].x < p[0].x) { p[0] = p[1]; p[1] = swap; }

                // Craft overlapping in distance share one plane.
                for (int again = 0; again < 2; again++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        if (p[j + 1].x < 1e29 && p[j].x + p[j].y > p[j + 1].x - p[j + 1].y)
                        {
                            float lo = min(p[j].x - p[j].y, p[j + 1].x - p[j + 1].y);
                            float hi = max(p[j].x + p[j].y, p[j + 1].x + p[j + 1].y);
                            p[j] = float2(0.5 * (lo + hi), 0.5 * (hi - lo));
                            p[j + 1] = p[j];
                        }
                    }
                }

                z = float3(p[0].x, p[1].x, p[2].x);
                reach = float3(p[0].y, p[1].y, p[2].y);
            }

            // How far along a line of sight a craft's near side is, taken as a round rod (its half width goes to the
            // corners of a square, so 0.7 of it), and how far the line passes it. Beside the craft it goes on
            // smoothly: this is filled at low resolution, and only counts on the craft itself.
            float CraftAt(int i, float3 eye, float3 rd, out float miss)
            {
                float3 rel = _CraftMid[i].xyz - eye;
                float3 a = _CraftAxis[i].xyz;
                float w = 0.7071 * _CraftMid[i].w;
                float relAlong = dot(rel, rd);
                float aAlong = dot(a, rd);
                float3 v = rel - rd * relAlong;
                float3 u = a - rd * aAlong;
                float uu = max(dot(u, u), 1e-6);
                float s = -dot(u, v) / uu;
                float3 off = v + u * s;
                float3 offEnd = v + u * clamp(s, -1.0, 1.0);
                miss = length(offEnd) - w;
                float across = sqrt(uu / max(dot(a, a), 1e-6));
                float side = relAlong + s * aAlong - sqrt(max(w * w - dot(off, off), 0.0)) / max(across, 1e-3);
                return clamp(side, relAlong - abs(aAlong) - w * across, relAlong + abs(aAlong));
            }

            // The same for the planes: each at the near side of its craft, or (sharing one) of the craft the line passes closest.
            float3 PlanesAt(float3 eye, float3 rd, float3 z, float3 reach)
            {
                float miss;
                #ifdef PLUME_ONE
                return float3(CraftAt(0, eye, rd, miss), 1e30, 1e30);
                #else
                float3 at = 1e30;
                float3 least = 1e30;
                float3 forward = -UNITY_MATRIX_V[2].xyz;
                for (int i = 0; i < (int)_Crafts; i++)
                {
                    float t = CraftAt(i, eye, rd, miss);
                    float3 closer = step(abs(dot(_CraftMid[i].xyz - eye, forward) - z), reach) * step(miss, least);
                    at = closer > 0.5 ? t : at;
                    least = closer > 0.5 ? miss : least;
                }

                // In the planes' own order also beside the craft, where one can swing past another (else the
                // layers don't add up): the craft the line passes closest keeps its place.
                if (at.y < at.x) { if (least.y < least.x) at.x = at.y; else at.y = at.x; }
                if (at.z < at.y) { if (least.z < least.y) at.y = at.z; else at.z = at.y; }
                at.x = min(at.x, at.y);
                return at;
                #endif
            }
            #endif

            // The bright point at a nozzle (every upper-stage photo has it): a square turned to the
            // camera (NozzlePoints.cs). Far smaller than a pixel, so at least NOZZLE_POINT_PIXELS
            // across; drawn by the camera whose stretch of view depth holds it.
            v2f Spot(appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                float3 ro = _WorldSpaceCameraPos;
                float3 centre = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float3 rel = centre - ro;
                float away = max(length(rel), 1e-3);
                float3 dir = rel / away;
                float pixelAngle = 2.0 / (_ScreenParams.y * abs(UNITY_MATRIX_P[1][1]));
                float width = max(NOZZLE_POINT_SIZE * max(v.piece.z, 0.3), NOZZLE_POINT_PIXELS * pixelAngle * away);

                // The square covers every line of sight that passes within 3.2 widths.
                float s = min(3.2 * width / away, 0.99);
                float size = away * s / sqrt(1.0 - s * s);
                float3 right = normalize(cross(abs(dir.y) < 0.95 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), dir));
                float3 up = cross(dir, right);
                o.worldPos = centre + (right * v.piece.x + up * v.piece.y) * size;
                o.pos = mul(UNITY_MATRIX_VP, float4(o.worldPos, 1.0));
                o.screenPos = ComputeScreenPos(o.pos);
                o.spot = float4(centre, width);

                // Points further apart than they are wide each keep their own light; falling
                // together, they share the light of the whole group.
                o.row = lerp(v.light.x, v.light.y, exp(-v.piece.w * v.piece.w / (width * width)));
                float viewDepth = dot(rel, -UNITY_MATRIX_V[2].xyz);
                if (_NozzlePoint <= 0.0 || viewDepth <= 0.0 || viewDepth < _PlumeRange.x || viewDepth >= _PlumeRange.y)
                {
                    o.pos = float4(2.0, 2.0, 2.0, 1.0);   // nothing: all corners in one place off the screen
                }

                return o;
            }

            v2f vert(appdata v)
            {
                if (_PlumeShow > 1.5)
                {
                    return Spot(v);
                }

                v2f o;
                o.spot = 0.0;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.screenPos = ComputeScreenPos(o.pos);
                o.row = v.piece.x;
                #ifdef PLUME_CRAFT
                Planes(_PlumeFill.x > 0.0 ? _PlumeEye.xyz : _WorldSpaceCameraPos, o.planes, o.reach);
                #endif
                return o;
            }

            float4 Texel(float x, float y)
            {
                return tex2Dlod(_Table, float4((x + 0.5) * _Table_TexelSize.x, (y + 0.5) * _Table_TexelSize.y, 0.0, 0.0));
            }

            // A ring row's value at fractional ring index u, linearly between neighbouring rings.
            float4 Ring(float u, float row, float n)
            {
                u = clamp(u, 0.0, n - 1.0);
                float i0 = floor(u);
                float i1 = min(i0 + 1.0, n - 1.0);
                return lerp(Texel(i0, row), Texel(i1, row), u - i0);
            }

            // The lobes at ring index u: how deep the dents are, contrast, number (the nearer nozzle ring's: they are flat
            // where it changes) and the angle × number of the first.
            float4 LobesAt(float u, float row, float n)
            {
                u = clamp(u, 0.0, n - 1.0);
                float i0 = floor(u);
                float4 a = Texel(i0, row);
                float4 b = Texel(min(i0 + 1.0, n - 1.0), row);
                bool same = abs(a.z - b.z) < 0.5;
                float t = u - i0;
                return float4(lerp(a.xy, b.xy, t), a.z, same ? lerp(a.w, b.w, t) : a.w);
            }

            // Around the axis: 1 on top of a lobe, near 0 in the narrow dent between two; the edge
            // follows this.
            float LobeEdge(float phase)
            {
                return sqrt(0.5 + 0.5 * cos(phase) + 0.02) / 1.00995;
            }

            // Wisps: irregular strands, by place across the plume (1: at its edge) and release time, so
            // they fly out with the gas; two sizes on top of each other. Never negative; the mean stays 1.
            #define WISP_RATE 0.31         // noise tiles per second of exhaust (one strand: PlumePieces.WispSeconds)
            #define WISP_AROUND 16.0       // about how many of the finer strands fit around the plume
            float Wisps(float2 across, float released, float strength)
            {
                float a = tex3Dlod(_Noise, float4(across * 0.13 + float2(0.37, 0.71), released * WISP_RATE * 0.6, 0.0)).r;
                float b = tex3Dlod(_Noise, float4(across * 0.31 + float2(0.83, 0.19), released * WISP_RATE + 0.5, 0.0)).r;
                float amount = WISP_GAIN * _Wisps * strength;
                return exp(amount * (a + b - 1.0) * WISP_EVEN - 0.5 * amount * amount);
            }

            #ifdef PLUME_EDDIES
            // Its own shader version (PlumeLowRes.Fill): as a mere branch it made every other plume a tenth slower.
            // Turbulence in exhaust blown back by the wind (PlumeEddies): noise fixed in the air, one tile
            // _EddySize metres, in two layers around _EddyFirst and _EddySecond that slide past each other.
            float _EddyStep;               // steps this much shorter in turbulent gas: finer in a cloud blown back, whose folds are sharper (PlumeEddies.Set)
            #define EDDY_STEP _EddyStep
            float _EddyFolds;              // 1: folded sheets with hollows (a cloud blown back), 0: filled puffs (a trailing plume that became a cloud)
            #define EDDY_SKIN -0.08        // keep the light the same as without
            #define EDDY_GAS -0.2
            // Billows (a tile has 6 of them) finer than the steps can't be sampled: every line of sight met others, which showed as
            // stripes when looking along the cloud. They fade out from this many billows a step to that many, down to a rest.
            #define EDDY_FROM 0.8
            #define EDDY_UNTIL 1.8
            #define EDDY_REST 0.1
            #define EDDY_SPREAD 0.25       // ...and the ragged edge they made becomes a soft one, this much wider (radii)
            // The gas lies in folded sheets: bright where the noise is near its middle (this wide), nearly dark between them;
            // more of it in the skin than inside; and how much more the edge and the creases stand out than in plain noise.
            #define EDDY_VEIN 0.12
            #define EDDY_HOLLOW 0.05
            #define EDDY_SHEET 1.7
            #define EDDY_INSIDE 0.45
            #define EDDY_OUTSIDE 1.7
            #define EDDY_EDGE 1.6
            #define EDDY_CREASE 1.3
            #define EDDY_FINER 1.5         // the finer layer fades out as if its billows were this many times smaller
            sampler3D _EddyNoise;
            float _EddySize;
            float4 _EddyFirst;
            float4 _EddySecond;
            float4x4 _EddyTurn;    // at an angle to the wind: along it, the repeats would show as bands

            float4 FirstEddies(float3 p)
            {
                return tex3Dlod(_EddyNoise, float4(mul((float3x3)_EddyTurn, p - _EddyFirst.xyz) / _EddySize, 0.0));
            }

            float4 SecondEddies(float3 p, float scale)
            {
                return tex3Dlod(_EddyNoise, float4(mul((float3x3)_EddyTurn, p - _EddySecond.xyz) / _EddySize * scale, 0.0));
            }

            // How much of the billows is left with steps this long (m).
            float Held(float step)
            {
                return lerp(1.0, EDDY_REST, smoothstep(EDDY_FROM, EDDY_UNTIL, 6.0 * step / _EddySize));
            }

            // The finer layer; where the steps are too long for it, the value (0.6) that gives all it is used for about its mean.
            float4 FinerEddies(float3 p, float scale, float step)
            {
                return lerp(0.6, SecondEddies(p, scale), Held(EDDY_FINER * step));
            }

            // The place among the folded sheets, in their widths from the middle of one, from a noise of the large and of the finer layer.
            float2 Folds(float large, float fine)
            {
                return (float2(large, fine) - 0.5) / float2(EDDY_VEIN, 1.5 * EDDY_VEIN);
            }

            // How bright the folded sheets are there.
            float Sheets(float large, float fine)
            {
                float2 off = Folds(large, fine);
                off = exp(-off * off);
                return EDDY_HOLLOW + EDDY_SHEET * off.x * (0.4 + 1.2 * off.y);
            }

            // A noise folded into round billows with sharp creases between them.
            float Billow(float noise)
            {
                return sqrt(saturate(abs(2.0 * noise - 1.0) * 2.2)) - 0.72;
            }

            // What SkinBetween needs of the skin at p (a: FirstEddies there).
            float3 SkinAt(float3 p, float4 a, float step)
            {
                float4 b = FinerEddies(p + (a.xyz - 0.5) * 0.1 * _EddySize, 3.0, step);
                return float3(Folds(a.z, b.y), 1.15 * (3.2 * (a.z - 0.5) + EDDY_CREASE * (1.5 * Billow(a.w) + 1.1 * Billow(b.x))) + EDDY_SKIN);
            }
            #endif

            struct Piece
            {
                float row;
                float3 origin;
                float span;
                float3 d;
                float s0;
                float3 e1;
                float sagFirst;
                float3 e2;
                float n;
                float3 lo;
                float hasStart;
                float3 hi;
                float hasEnd;
                float3 startPlane;
                float steps;
                float3 endPlane;
                float3 side;
                float offset;
                float3 grid;     // the nozzle's place, and the log grid's start and 1 / length
                float3 first;
                float3 last;
            };

            Piece ReadPiece(float row)
            {
                Piece k;
                k.row = row;
                float y = row + 3.0;
                float4 c0 = Texel(CONSTANTS + 0.0, y);
                float4 c1 = Texel(CONSTANTS + 1.0, y);
                float4 c2 = Texel(CONSTANTS + 2.0, y);
                float4 c3 = Texel(CONSTANTS + 3.0, y);
                float4 c4 = Texel(CONSTANTS + 4.0, y);
                float4 c5 = Texel(CONSTANTS + 5.0, y);
                float4 c6 = Texel(CONSTANTS + 6.0, y);
                float4 c7 = Texel(CONSTANTS + 7.0, y);
                float4 c8 = Texel(CONSTANTS + 8.0, y);
                k.origin = c0.xyz; k.span = max(c0.w, 1e-3);
                k.d = c1.xyz; k.s0 = max(c1.w, 1e-3);
                k.e1 = c2.xyz; k.sagFirst = c2.w;
                k.e2 = c3.xyz; k.n = max(c3.w, 2.0);
                k.lo = c4.xyz; k.hasStart = c4.w;
                k.hi = c5.xyz; k.hasEnd = c5.w;
                k.startPlane = c6.xyz; k.steps = clamp(c6.w, 1.0, (float)HARD_STEPS);
                k.endPlane = c7.xyz;
                k.side = c8.xyz; k.offset = c8.w;
                k.grid = Texel(CONSTANTS + 9.0, y).xyz;
                k.first = Texel(0.0, row).xyz;
                k.last = Texel(k.n - 1.0, row).xyz;
                return k;
            }

            // Place on the log grid, finest at the nozzle (0 to 1).
            float OnGrid(Piece k, float s)
            {
                float away = clamp(s, 0.0, k.span) - k.grid.x;
                return saturate((sign(away) * log(1.0 + abs(away) / k.s0) - k.grid.y) * k.grid.z);
            }

            // Distance along the piece -> fractional ring index (log grid: fine near the nozzle).
            float IndexOf(Piece k, float s)
            {
                float g = OnGrid(k, s) * (INDEX_SIZE - 1.0);
                float i0 = floor(g);
                float i1 = min(i0 + 1.0, INDEX_SIZE - 1.0);
                float y = k.row + 3.0;
                return lerp(Texel(i0, y).r, Texel(i1, y).r, g - i0);
            }

            // The same, in y how dense the smoke is there, and in z and w the change per metre of the
            // radius and of the dents between lobes.
            float4 IndexAndSmoke(Piece k, float s)
            {
                float g = OnGrid(k, s) * (INDEX_SIZE - 1.0);
                float i0 = floor(g);
                float i1 = min(i0 + 1.0, INDEX_SIZE - 1.0);
                float y = k.row + 3.0;
                return lerp(Texel(i0, y), Texel(i1, y), g - i0);
            }

            // How far gas at distance r from the axis lags behind its ring: on a sphere of radius
            // _DomeCurve × R through the ring's edge, and beyond the edge as much as there.
            float Sag(float r, float R)
            {
                if (_DomeCurve <= 0.0)
                {
                    return 0.0;
                }

                float D = _DomeCurve * R;
                float rr = min(r, R);
                return D - sqrt(max(D * D - rr * rr, 0.0));
            }

            // The gas at p: density × light / R (dens), the local radius (for the step length) and
            // how far p is at least from any gas (for skipping empty space).
            // Streaks: around the axis, Streak Count soft lines of uneven brightness, wandering
            // slowly along the gas; Streak Strength 0 none, 1 dark between them. The mean stays 1,
            // so the plume's total light doesn't change. Mirrors march_preview.streaks.
            // Streak Count below 0 (Automatic): one per lobe, in the same place.
            float Streaks(float2 across, float released, float4 lobe)
            {
                bool own_ = _StreakCount >= 0.0;
                float count = own_ ? _StreakCount : lobe.z;
                float strength = own_ ? _StreakStrength : _StreakStrength * saturate(lobe.y * 8.0);
                if (count < 0.5 || strength <= 0.0)
                {
                    return 1.0;
                }

                float angle = atan2(across.y, across.x);
                float wander = 2.0 * (tex3Dlod(_Noise, float4(0.21, 0.63, released * 0.04, 0.0)).r - 0.5);
                float phase = count * angle + wander + (own_ ? 0.0 : lobe.w);
                float c = 0.5 + 0.5 * cos(phase);
                float streak = c * c * c / 0.3125;
                float which = fmod(floor(phase / 6.2831853 + 0.5) + 1000.0 * count, count);
                float own = 0.4 + 1.2 * tex3Dlod(_Noise, float4(which * 0.137, 0.41, 0.77, 0.0)).r;
                return max(1.0 + strength * (streak * own - 1.0), 0.0);
            }

            // At a sample, for the thin parts: f = r - shellR (outside the shell), its rate along
            // the line of sight, the shell's strength and width (at least a pixel, same light), and
            // the same for the core (distance to the axis). Mirrors march_preview.shell_state.
            struct Thin
            {
                float f;
                float S;
                float fp;
                float w;
                float A;
                float r;
                float rp;
                float cw;
                float Ac;
                float2 side;     // across the axis (m), for the shell's streaks
                float pixel;
                float released;  // when this gas left the nozzle
                #ifdef PLUME_EDDIES
                float turbulent; // how turbulent its gas is
                float3 skin;     // place among the skin's folded sheets (Folds), and its billows
                #endif
                float4 lobe;     // LobesAt
                float3 wisp;     // place across the plume in the gas's own frame, and how strong its wisps are
                float on;   // 1 within the plume's length, 0 ahead of the nozzle or past the end
            };

            // Abramowitz & Stegun 7.1.26: within 1.5e-7.
            float Erf(float x)
            {
                float a = abs(x);
                float k = 1.0 / (1.0 + 0.3275911 * a);
                float y = 1.0 - (((((1.061405429 * k - 1.453152027) * k) + 1.421413741) * k - 0.284496736) * k + 0.254829592) * k * exp(-a * a);
                return x < 0.0 ? -y : y;
            }

            // Mean of exp(-g^2) while g goes linearly from g0 to g1 (e0, e1: Erf of both).
            float GaussMean(float g0, float g1, float e0, float e1)
            {
                float dg = g1 - g0;
                float m = 0.5 * (g0 + g1);
                bool flat = abs(dg) < 0.01;
                return flat ? exp(-m * m) : 0.8862269 * (e1 - e0) / (flat ? 1.0 : dg);
            }

            #ifdef PLUME_EDDIES
            // How bright the cloud's skin is between two samples (Thin.skin): light on the billows, dark in the creases. A folded
            // sheet is thinner than a step: read at one place per step, each line of sight hit or missed it: stripes when looking
            // along the cloud. In a straight line from a to b it is exp(-(A s^2 + 2 B s + C)), which adds up exactly.
            float SkinBetween(float3 a, float3 b, float turbulent)
            {
                float2 d = b.xy - a.xy;
                float A = max(dot(d, d), 1e-4);
                float B = dot(a.xy, d);
                float root = sqrt(A);
                float both = 0.8862269 / root * exp(min(B * B / A - dot(a.xy, a.xy), 0.0)) * (Erf((A + B) / root) - Erf(B / root));
                float large = GaussMean(a.x, b.x, Erf(a.x), Erf(b.x));
                float sheets = lerp(1.0, EDDY_HOLLOW + EDDY_SHEET * (0.4 * large + 1.2 * both), _EddyFolds);
                return lerp(1.0, sheets, turbulent) * 0.5 * (exp(turbulent * a.z) + exp(turbulent * b.z));
            }
            #endif

            // Integral over a step of length L of exp(-g^2), with g (distance in widths) and its rates
            // gp known at both ends. Where g turns within the step (the line of sight grazing the
            // shell: the outline) it is split there, and at least the tangent value; curved (0..1)
            // blends that out over long steps, where a curve through both ends isn't reliable.
            float GaussStep(float g0, float g1, float gp0, float gp1, float L, float curved)
            {
                float result = 0.0;
                bool turns = gp0 < 0.0 && gp1 > 0.0 && curved > 0.0;
                if (turns || g0 * g1 < 0.0 || min(abs(g0), abs(g1)) < 3.0)
                {
                    float e0 = Erf(g0);
                    float e1 = Erf(g1);
                    result = L * GaussMean(g0, g1, e0, e1);
                    float c = (g1 - g0 - gp0 * L) / max(L * L, 1e-12);
                    if (turns && c > 0.0)
                    {
                        float sm = clamp(-0.5 * gp0 / max(c, 1e-20), 0.0, L);
                        float gm = min(g0 + gp0 * sm + c * sm * sm, min(g0, g1));
                        float em = Erf(gm);
                        float split = sm * GaussMean(g0, gm, e0, em) + (L - sm) * GaussMean(gm, g1, em, e1);
                        float tangent = min(1.8128 / sqrt(max(c, 1e-20)), L) * exp(-gm * gm);
                        result = lerp(result, max(split, tangent), curved);
                    }
                }

                return result;
            }

            // Shell and core light between samples a and b, L apart. Distances are compared in widths
            // of each end's own shell: averaging the widths instead made a sample just ahead of the
            // nozzle and one far down the wide plume fake a crossing (dots ahead of the engine).
            // The strength averages what is conserved: strength × width. Only between samples both
            // within the plume's length: light of the wide plume further on, squeezed into the
            // pixel-wide sample ahead of the nozzle, showed as a dotted spike in front.
            // The shell's streaks are taken where the line of sight meets the shell, not at the samples:
            // those fall differently for every pixel, which would show as a grid. Finer than a few
            // pixels (many streaks, far away) they fade into their mean.
            float Between(Thin a, Thin b, float L)
            {
                L = max(L, 1e-6);
                float w = 0.5 * (a.w + b.w);
                float A = 0.5 * (a.A * a.w + b.A * b.w) / w;
                float g0 = a.f / a.w;
                float g1 = b.f / b.w;
                float dw = (b.w - a.w) / L;
                // No curve either where the width changes a lot over the step.
                float curved = (1.0 - smoothstep(0.75, 1.25, L / (a.S + b.S))) * smoothstep(0.2, 0.5, min(a.w, b.w) / max(a.w, b.w));
                #ifdef PLUME_EDDIES
                // Nor at a billowing edge: its slope at the samples leaves the billows out, which put false outlines where the samples fell.
                curved *= 1.0 - saturate(a.turbulent + b.turbulent);
                #endif
                float shell = A * min(GaussStep(g0, g1, (a.fp - g0 * dw) / a.w, (b.fp - g1 * dw) / b.w, L, curved), LIMB_CAP * 1.7724539 * w);
                bool streaks = abs(_StreakCount) >= 0.5 && _StreakStrength > 0.0;
                bool lobes = a.lobe.y + b.lobe.y > 1e-4;
                bool wisps = _Wisps > 0.0 && a.wisp.z + b.wisp.z > 1e-3;
                #ifdef PLUME_EDDIES
                float turbulent = 0.5 * (a.turbulent + b.turbulent);
                #else
                const float turbulent = 0.0;
                #endif
                if (shell > 0.0 && (streaks || lobes || wisps || turbulent > 0.0))
                {
                    float2 near = float2(exp(-min(g0 * g0, 50.0)), exp(-min(g1 * g1, 50.0)));
                    float at = g0 * g1 < 0.0 ? g0 / (g0 - g1) : near.y / max(near.x + near.y, 1e-30);
                #ifdef PLUME_EDDIES
                    if (turbulent > 0.0)
                    {
                        shell *= lerp(1.0, EDDY_OUTSIDE, turbulent) * SkinBetween(a.skin, b.skin, turbulent * Held(L));
                    }
                #endif

                    float2 side = lerp(a.side, b.side, at);
                    float4 lobe = float4(lerp(a.lobe.xy, b.lobe.xy, at), a.lobe.z, abs(a.lobe.z - b.lobe.z) < 0.5 ? lerp(a.lobe.w, b.lobe.w, at) : a.lobe.w);
                    float around = 6.2831853 * length(side);
                    float crossing = length(b.side - a.side);
                    if (lobes && lobe.z > 1.5)
                    {
                        float wide = around / lobe.z;
                        float held = 1.0 - smoothstep(0.5, 1.2, crossing / max(wide, 1e-6));
                        shell *= 1.0 + held * lobe.y * cos(lobe.z * atan2(side.y, side.x) + lobe.w);
                    }

                    if (wisps)
                    {
                        // Like the streaks: finer than a few pixels, or crossed by one step, they fade out.
                        float strand = around / WISP_AROUND;
                        float clear = smoothstep(2.0, 6.0, strand / max(lerp(a.pixel, b.pixel, at), 1e-6)) * (1.0 - smoothstep(0.7, 1.8, crossing / max(strand, 1e-6)));
                        float3 wisp = lerp(a.wisp, b.wisp, at);
                        if (clear * wisp.z > 0.0)
                        {
                            shell *= Wisps(wisp.xy, lerp(a.released, b.released, at), clear * wisp.z);
                        }
                    }

                    float apart = around / max(_StreakCount < 0.0 ? lobe.z : _StreakCount, 1.0);
                    float seen = smoothstep(2.0, 6.0, apart / max(lerp(a.pixel, b.pixel, at), 1e-6));
                    // Nor where one step runs across them: along the outline.
                    seen *= 1.0 - smoothstep(0.35, 0.9, crossing / max(apart, 1e-6));
                    if (streaks && seen > 0.0)
                    {
                        shell *= lerp(1.0, Streaks(side, lerp(a.released, b.released, at), lobe), seen);
                    }
                }

                float cw = 0.5 * (a.cw + b.cw);
                float Ac = 0.5 * (a.Ac * a.cw * a.cw + b.Ac * b.cw * b.cw) / (cw * cw);
                g0 = a.r / a.cw;
                g1 = b.r / b.cw;
                dw = (b.cw - a.cw) / L;
                float core = Ac * GaussStep(g0, g1, (a.rp - g0 * dw) / a.cw, (b.rp - g1 * dw) / b.cw, L, smoothstep(0.2, 0.5, min(a.cw, b.cw) / max(a.cw, b.cw)));
                return (shell + core) * min(a.on, b.on);
            }

            #ifdef PLUME_WALL
            // Another craft's exhaust stops this one (PlumeWall), its own shader version so other plumes don't get slower. Gas
            // released t seconds after they met goes no further by its share then; gas that was already past flies on.
            float4 _WallMid;    // the wall's middle, w: the ring's radius (m)
            float4 _WallAxis;   // the way the wall faces, w: how far it is bent
            float4 _WallTime;   // x: seconds since they met, y: seconds per share, z: the side this plume comes from, w: 1
            float _WallShare[32];

            float Passes(float3 p, float age, float step)
            {
                float since = (_WallTime.x - age) / _WallTime.y;
                if (since <= -1.0)
                {
                    return 1.0;
                }

                float at = clamp(since, 0.0, 30.99);
                float share = lerp(_WallShare[(int)at], _WallShare[(int)at + 1], frac(at)) * saturate(since + 1.0);
                float3 o = (p - _WallMid.xyz) / _WallMid.w;
                float x = dot(o, _WallAxis.xyz);
                float rr = dot(o, o) - x * x;
                float slope = 2.0 * _WallAxis.w;
                float past = _WallTime.z * (x - _WallAxis.w * rr) / sqrt(1.0 + slope * slope * rr);
                float soft = max(0.06, 0.5 * step / _WallMid.w);
                return 1.0 - share * smoothstep(-soft, soft, past);
            }
            #endif

            void Gas(Piece k, float3 p, float step, float3 rd, float pixel, out float dens, out float smoke, out float Rhere, out float empty, out float across1, out Thin th)
            {
                float sd = dot(p - k.origin, k.d);
                float u = IndexOf(k, sd);

                // One correction towards the point's own place on the (possibly curved) axis.
                float3 C = Ring(u, k.row, k.n).xyz;
                float3 T = normalize(Ring(u, k.row + 1.0, k.n).xyz);
                float cosTD = max(dot(T, k.d), 0.3);
                // (From that ring's own distance: ahead of the nozzle or past the end the table
                // stays at its first or last ring.)
                sd = clamp(sd, 0.0, k.span) + dot(p - C, T) / cosTD;
                u = IndexOf(k, sd);
                float4 a0 = Ring(u, k.row, k.n);
                float4 a1 = Ring(u, k.row + 1.0, k.n);
                float slope = Ring(u, k.row + 2.0, k.n).w;
                C = a0.xyz;
                float R0 = max(a0.w, 0.3);
                T = normalize(a1.xyz);
                cosTD = max(dot(T, k.d), 0.3);
                float3 off = p - C;
                float along = dot(off, T);
                float3 perp = off - T * along;
                float r = length(perp);

                // Domes: gas at distance r from the axis lags behind: it belongs to a ring further on.
                float here = clamp(sd, 0.0, k.span) + along / cosTD;
                float sg = here + Sag(r, R0) / cosTD;

                // Within the piece: at a joint, the line of sight is cut off at the plane shared with
                // the neighbouring piece (Plume); at the plume's own ends and at folds, the gas
                // coordinate, softly over about a sample step.
                float soft = clamp(0.5 * step, 0.15 * R0, 0.3 * R0);
                float inside = k.hasStart > 0.5 ? 1.0 : smoothstep(-soft, soft, sg);
                inside *= k.hasEnd > 0.5 ? 1.0 : smoothstep(-soft, soft, k.span - sg);

                float4 us = IndexAndSmoke(k, sg);
                float ug = us.x;
                float4 g0 = Ring(ug, k.row, k.n);
                float4 g1 = Ring(ug, k.row + 1.0, k.n);
                float4 g2 = Ring(ug, k.row + 2.0, k.n);
                float R = max(g0.w, 0.3);
                float light = max(g1.w, 0.0);
                float age = g2.x;
                float released = g2.y;
                float rough = g2.z;
                #ifdef PLUME_WALL
                inside *= Passes(p, age, step);
                #endif

                // Waves and lumps, keyed to the gas itself: bands across the flow (release time)
                // broken up around the axis, growing over the gas's first seconds.
                float3 e1 = k.side - T * dot(k.side, T);
                e1 = dot(e1, e1) > 1e-6 ? normalize(e1) : normalize(cross(T, float3(0.0, 1.0, 0.1)));
                float3 e2 = cross(T, e1);
                float2 across = float2(dot(perp, e1), dot(perp, e2)) / R;
                float3 q = float3(across * 0.1, released * 0.35);
                float lump = max(rough, 0.0) * saturate(age / 2.0);
                #ifdef PLUME_EDDIES
                float turbulent = saturate(-rough);
                th.skin = 0.0;
                th.turbulent = turbulent;
                #endif
                float n1 = 0.5;
                float n2 = 0.5;
                if (lump > 0.01)
                {
                    n1 = tex3Dlod(_Noise, float4(q, 0.0)).r;
                    n2 = tex3Dlod(_Noise, float4(q * 2.3 + float3(0.37, 0.11, 0.71), 0.0)).r;
                }


                // Lobes: the edge, and with it all gas but the core, reaches out further in them.
                float4 lobe = LobesAt(ug, k.row + 4.0, k.n);
                float shape = 1.0;
                float grow = g2.w;   // how fast it moves out along the axis
                float phases = 0.0;  // how fast the line of sight crosses the lobes (radians per metre)
                float bend = 0.0;    // how fast the edge moves out per radian around the axis (m)
                float inLobe = 1.0;
                if (lobe.y > 1e-4 && lobe.z > 1.5)
                {
                    float turn = lobe.z * atan2(across.y, across.x) + lobe.w;
                    float edge = LobeEdge(turn);
                    shape = max(1.0 - lobe.x * (1.0 - edge), 0.05);
                    bend = -0.25 * R * lobe.x * lobe.z * sin(turn) / (edge * 1.02);
                    grow = us.z * shape - R * us.w * (1.0 - edge);
                    phases = lobe.z * abs(dot(rd, cross(T, perp))) / max(r * r, 0.1 * R * R) * saturate(2.5 * lobe.x);
                    // Fading out towards the axis, where all angles meet.
                    inLobe = 1.0 + lobe.y * cos(turn) * smoothstep(0.1, 0.6, r / (R * shape));
                }

                // Wisps, in all the gas but the core.
                th.wisp = 0.0;
                float thickness = _ShellThickness;
                float4 own = _Wisps > 0.0 || _SoftEdge > 0.0 ? Ring(ug, k.row + 5.0, k.n) : 0.0;

                // Soft Edge: the higher up the gas was released, the thicker its shell, with the same light.
                if (_SoftEdge > 0.0)
                {
                    float softest = max(_ShellThickness, min(SOFT_THICKER * _ShellThickness, SOFT_MOST));
                    thickness = lerp(_ShellThickness, softest, saturate(_SoftEdge * own.w));
                }

                if (_Wisps > 0.0)
                {
                    own.xy /= max(length(own.xy), 1e-3);
                    th.wisp = float3(across.x * own.x + across.y * own.y, across.y * own.x - across.x * own.y, own.z);
                    if (own.z > 1e-3 && r < 1.5 * R)
                    {
                        float strand = 6.2831853 * R / WISP_AROUND;
                        inLobe *= Wisps(th.wisp.xy, released, own.z * smoothstep(2.0, 6.0, strand / max(pixel, 1e-6)));
                    }
                }

                float4 jelly = Ring(ug, k.row + 6.0, k.n);
                #ifdef PLUME_EDDIES
                if (turbulent > 0.0)
                {
                    float held = turbulent * Held(step);
                    // The edge bulges in and out in three dimensions, and the gas inside comes in clumps.
                    float3 churn = Ring(ug, k.row + 7.0, k.n).xyz;   // how far the layers have slid (PlumeRing.Churn)
                    float4 a = FirstEddies(p - churn);
                    float4 b = FinerEddies(p + churn + (a.x - 0.5) * 0.15 * _EddySize, 2.0, step);
                    th.skin = SkinAt(p + churn, a, step);
                    float bulge = EDDY_EDGE * (1.15 * (a.x - 0.5) + 0.6 * (abs(2.0 * b.x - 1.0) - 0.28));

                    // In a trailing plume the edge starts with small ripples (the finer billows) and only gets the large waves further
                    // downstream: at once, one of those stood out as a step in an edge that was still smooth.
                    float ripple = EDDY_EDGE * (0.5 * turbulent * (a.x - 0.5) + 0.35 * (abs(2.0 * b.x - 1.0) - 0.28));
                    shape *= 1.0 + held * clamp(lerp(lerp(ripple, bulge, turbulent * turbulent), bulge, _EddyFolds > 0.5 ? 1.0 : 0.0), -0.6, 0.8);
                    inLobe *= exp(held * (5.0 * (a.y - 0.5) + 2.8 * (b.y - 0.5) + EDDY_GAS)) * lerp(1.0, Sheets(a.y, b.y), held * _EddyFolds) * lerp(1.0, EDDY_INSIDE, turbulent * _EddyFolds);
                }
                #endif

                float shellR = R * shape * (1.0 + lump * 0.3 * (n1 - 0.5));
                thickness *= lerp(1.0, JELLY_THIN, jelly.y);
                float thick = thickness * R;
                float inner = _InnerGas * (1.0 - smoothstep(0.4 * shellR, shellR, r)) * max(0.0, 1.0 + lump * 0.4 * (n1 - 0.5));
                float narrow = max(jelly.x, 0.3);
                float coreW = _CoreWidth * narrow + 0.5;
                // Streaks in the inner gas, fading out towards the shell, which has its own (Between).
                float nearAxis = 1.0 - smoothstep(0.2, 0.8, r / max(shellR, 1e-6));
                float st = 1.0;
                if (nearAxis > 0.0 && inner > 0.0)
                {
                    st += (Streaks(across, released, lobe) - 1.0) * nearAxis;
                }

                float streaks = st;
                st *= inLobe;

                // While there is smoke in the gas its light has the smoke's soft shape; the shell, core
                // and streaks come in as the smoke goes out, so the trail turns white as a whole.
                float allLight = light / R;
                float fan = 0.0;
                if (jelly.y > 0.0)
                {
                    // Jellyfish: less gas inside, the plume's own narrower cone near the engine, a soft glow around the edge.
                    st *= lerp(1.0, JELLY_INNER, jelly.y);
                    float from = (r - shellR) / (0.4 * R);
                    fan = jelly.y * inLobe * (saturate(jelly.x) * jelly.z * JELLY_FAN * _InnerGas * (1.0 - smoothstep(0.1 * narrow, narrow, r)) * pow(saturate(1.0 - narrow / R), 3.0) * R / narrow + JELLY_HALO * exp(-from * from));
                }

                float clear = us.y > 0.0 ? light * LIGHT_SHARE / (light * LIGHT_SHARE + us.y) : 1.0;
                float wCore = allLight * clear;
                // Hardly any air: nothing holds the gas in a shell, it thins from the middle outwards (the smoke's shape too).
                float wLight = wCore * (1.0 - saturate(jelly.w));
                float soft2 = inLobe * exp(-2.0 * r * r / (R * R * shape * shape));
                dens = inside * ((inner * st + fan) * wLight + SOFT_LIGHT * soft2 * lerp(1.0, streaks, saturate(jelly.w)) * (allLight - wLight));
                th.on = inside;

                // Smoke: soft and full, densest in the middle; straight through the middle it adds up
                // to the ring's own value (the integral of exp(-2 x²) is 1.2533).
                smoke = us.y > 0.0 ? inside * us.y * soft2 / (1.2533 * R) * max(0.0, 1.0 + lump * 1.2 * (n2 - 0.5)) : 0.0;

                // The shell (its total light Shell Brightness, whatever its thickness) and the core
                // (a narrow streak along the axis, lasting Core Time): thin, so added up between
                // samples (Between), not sampled.
                float cT = dot(rd, T);
                float3 rdp = rd - T * cT;
                float dr = dot(perp, rdp) / max(r, 1e-6);
                th.f = r - shellR;
                th.S = shellR;
                th.fp = dr - grow * cT - bend * dot(rd, cross(T, perp)) / max(r * r, 0.01 * R * R);
                th.lobe = lobe;
                th.w = max(thick, pixel);
                #ifdef PLUME_EDDIES
                float spread = turbulent * max(EDDY_SPREAD * R * (1.0 - Held(step)), 0.5 * step);   // never sharper than the steps can follow
                th.w = sqrt(th.w * th.w + spread * spread);
                #endif
                th.A = lerp(1.0, JELLY_EDGE, jelly.y) * _ShellBrightness * (SHELL_REF / thickness) * max(0.0, 1.0 + lump * 0.6 * (n2 - 0.5)) * wLight * thick / th.w;
                th.side = across * R;
                th.pixel = pixel;
                th.released = released;
                th.r = r;
                th.rp = dr;
                th.cw = max(coreW, pixel);
                th.Ac = saturate(jelly.x) * jelly.z * lerp(1.0, JELLY_CORE, jelly.y) * R / max(narrow, 0.3) * _CoreBrightness * exp(-age / _CoreTime) * wCore * (coreW / th.cw) * (coreW / th.cw);

                // At least this far from any gas: outside REACH radii of the axis, or ahead of the
                // piece's start. Along this line of sight the distance to the axis changes by at most
                // the sine of its angle to the axis per metre and the plume's width by widen × the
                // cosine, so a side view reaches the gas in a step or two (0.1: for a curved axis).
                float widen = min(REACH * slope, 8.0);
                float sinT = length(rdp);
                empty = max(r - REACH * R0, 0.0) / min(sinT + widen * abs(cT) + 0.1, sqrt(1.0 + widen * widen));
                // Along the axis the gas changes slowly: up to twice the step (views down the tube).
                float nearShell = 1.0 - smoothstep(SHELL_NEAR, 2.0 * SHELL_NEAR, abs(th.f) / R0);
                Rhere = R0 / max(sinT, 0.5) * lerp(1.0, SHELL_STEP, nearShell * smoothstep(0.03, 0.15, slope) * (1.0 - smoothstep(0.4, 0.7, sinT)));
                across1 = CROSS_SHARE * R0 / max(sinT, 1e-3);
                if (jelly.y * jelly.z > 0.0)
                {
                    // The core and cone near the engine are much narrower than the plume: finer steps close to them.
                    float finer = max(2.0 * narrow, r) / max(sinT, 0.5);
                    Rhere = min(Rhere, finer);
                    across1 = min(across1, CROSS_SHARE * finer);
                }

                #ifdef PLUME_EDDIES
                if (turbulent > 0.0)
                {
                    Rhere *= lerp(1.0, EDDY_STEP, turbulent);
                    across1 *= lerp(1.0, EDDY_STEP, turbulent);
                }
                #endif

                // Across the lobes: at most LOBE_STEP of one per step (longer where the dents are shallow).
                if (phases > 0.0 && r < 1.5 * R)
                {
                    float most = LOBE_STEP / phases;
                    Rhere = min(Rhere, max(most / STEP_SHARE, 0.2 * R0));
                    across1 = min(across1, max(most, 0.12 * R0));
                }

                // Ahead of the nozzle: up to the plane where the first gas can be. (Counting the
                // distance to the nozzle more than once here made rays jump through the shell, or
                // just not, by where their samples fell: a grid of dots around the craft.)
                float ahead = (-here - k.sagFirst) * cosTD;
                empty = max(empty, 0.95 * max(ahead, 0.0) / max(cT, 0.1));
            }

            // The view depth _Low's distances count from: the plume's start (_HullOrigin), the same while filling and showing.
            float DepthFrom(float3 eye)
            {
                return dot(_HullOrigin.xyz - eye, -UNITY_MATRIX_V[2].xyz);
            }

            // The depth buffer's value at a view depth, kept inside the camera's range.
            float DepthAt(float away)
            {
                float2 zw = float2(UNITY_MATRIX_P[2][2] * -away + UNITY_MATRIX_P[2][3], UNITY_MATRIX_P[3][2] * -away + UNITY_MATRIX_P[3][3]);
                return saturate(zw.x / max(zw.y, 1e-6));
            }

            // Close View: how much of a plume shows with the camera this far (m) from its engines.
            // Next to the engine a real one is only a few percent as bright as things in sunlight
            // (References/mvac-1 to 3); from CLOSE_UNTIL on all of it shows.
            float LeftAt(float away)
            {
                float x = log(max(away, CLOSE_FROM) / CLOSE_FROM) / log(CLOSE_UNTIL / CLOSE_FROM);
                return lerp(_CloseView, 1.0, smoothstep(0.0, 1.0, x));
            }

            float4 SpotLight(v2f i, out float depth)
            {
                float3 rel = i.spot.xyz - _WorldSpaceCameraPos;
                float3 rd = normalize(i.worldPos - _WorldSpaceCameraPos);
                float3 off = rel - rd * dot(rd, rel);
                depth = DepthAt(dot(rel, -UNITY_MATRIX_V[2].xyz));
                float light = _NozzlePoint * i.row * exp(-dot(off, off) / (i.spot.w * i.spot.w));
                return float4(_Color.rgb * _PlumeTint.rgb * light * LeftAt(length(rel)), 0.0);
            }

            // Light levels off softly towards Light Limit: along the plume's axis it adds up to many times what a side view gives.
            float Limited(float light)
            {
                return _LightLimit > 0.0 ? _LightLimit * (1.0 - exp(-light * SHOWN / _LightLimit)) / SHOWN : light;
            }

            // How much air the sunlight crossed on its way to p: 0 with the sun well up, 1 once it comes past the planet's edge, and the
            // depth of the air it crossed on top of that. One number per spot, stored in _Low's a (times the light), so that places blend.
            float Dusk(float3 p)
            {
                float3 toCentre = _DuskPlanet.xyz - p;
                float along = dot(toCentre, _DuskSun.xyz);
                float low = smoothstep(-_DuskAir.z, _DuskAir.z, along);
                float over = length(toCentre - _DuskSun.xyz * along) - _DuskPlanet.w;
                return low * (1.0 + min(_DuskAir.x * exp(min(-over / _DuskAir.y, 5.0)), 8.0));
            }

            // Its colour: white, a little blue high up (the ozone takes out some yellow), then gold, orange and red. As bright as white in its
            // strongest colour: how dark it gets is in the rings' light.
            float3 Hue(float dusk)
            {
                float3 blue = lerp(1.0, float3(0.80, 0.92, 1.0), saturate(dusk));
                // (Never quite red: the rest of the sky, and light that bounced around in the air, adds a little of every colour.)
                float depth = 3.0 * (1.0 - exp(-max(dusk - 1.0, 0.0) / 3.0));
                float3 left = blue * exp(-depth * float3(0.5, 1.0, 1.9)) + 0.02;
                left /= max(left.r, max(left.g, left.b));

                // Up to 1 from white to these colours, above that deeper ones, as cameras show them.
                return _DuskSun.w <= 1.0 ? lerp(1.0, left, _DuskSun.w) : pow(left, _DuskSun.w);
            }

            // Light (limited) and smoke as a colour to add and (a) how much of what is behind to hide.
            float4 Finish(float light, float smoke, float3 hue)
            {
                float most = max(_SmokeColour.a, 0.01);
                float hide = smoke > 0.0 ? most * (1.0 - exp(-smoke / most)) : 0.0;
                float left = lerp(LeftAt(length(_Engine.xyz - _WorldSpaceCameraPos) - _Engine.w), 1.0, _EngineGone);
                return left * float4(_Color.rgb * hue * _PlumeTint.rgb * light * SHOWN + _SmokeColour.rgb * _PlumeTint.rgb * hide, hide);
            }

            // A low-resolution texture scaled up softly: a bicubic B-spline in four bilinear reads.
            float4 LowSmooth(sampler2D low_, float2 n, float2 uv)
            {
                float2 p = uv * n - 0.5;
                float2 whole = floor(p);
                float2 f = p - whole;
                float2 w0 = (1.0 - f) * (1.0 - f) * (1.0 - f) / 6.0;
                float2 w1 = (4.0 - 6.0 * f * f + 3.0 * f * f * f) / 6.0;
                float2 w3 = f * f * f / 6.0;
                float2 w2 = 1.0 - w0 - w1 - w3;
                float2 g0 = w0 + w1;
                float2 g1 = w2 + w3;
                float2 a = (whole - 0.5 + w1 / g0) / n;
                float2 b = (whole + 1.5 + w3 / g1) / n;
                if (_LowEven > 0.5)
                {
                    // Exactly the mean of two by two pixels, softly: as smooth, and nothing of a pattern that repeats every two is left.
                    a = uv - 0.5 / n;
                    b = uv + 0.5 / n;
                    g0 = 0.5;
                    g1 = 0.5;
                }

                float4 low = g0.x * tex2Dlod(low_, float4(a.x, a.y, 0.0, 0.0)) + g1.x * tex2Dlod(low_, float4(b.x, a.y, 0.0, 0.0));
                float4 high = g0.x * tex2Dlod(low_, float4(a.x, b.y, 0.0, 0.0)) + g1.x * tex2Dlod(low_, float4(b.x, b.y, 0.0, 0.0));
                return g0.y * low + g1.y * high;
            }

            // The plume's box in the scene when it is drawn at low resolution.
            float4 Show(v2f i, bool insideOnly, out float depth)
            {
                depth = i.pos.z;
                float3 ro = _WorldSpaceCameraPos;
                float3 rel = ro - _HullOrigin.xyz;
                float3 o = float3(dot(rel, _HullD.xyz), dot(rel, _HullE1.xyz), dot(rel, _HullE2.xyz));
                bool inside = all(o >= _HullLo.xyz) && all(o <= _HullHi.xyz);
                #ifdef PLUME_CRAFT
                // The same for every layer, so one pass draws them all, furthest first: smoke needs that order.
                inside = inside || all(abs(ro - _CraftBox.xyz) <= _CraftBox.w);
                #endif

                if (inside != insideOnly || _PlumeRange.y <= _PlumeRange.x)
                {
                    discard;
                }

                #ifdef PLUME_CRAFT
                // Away from the craft the last layer shows everything.
                bool split = false;
                if (_Crafts > 0.5)
                {
                    split = ByCraft(ro, PixelRay(i.pos.xy));
                    if (!split && round(i.row) < round(_Crafts))
                    {
                        discard;
                    }
                }
                #endif

                float2 uv = i.screenPos.xy / max(i.screenPos.w, 1e-6);
                float4 low = LowSmooth(_Low, _Low_TexelSize.zw, uv);
                float3 hue = _DuskSun.w > 0.0 ? Hue(low.w / max(low.x, 1e-6)) : 1.0;
                float shown = low.x + low.z / SHOWN;
                float away = DepthFrom(ro) + low.y / max(shown, 1e-6) * DEPTH_UNIT;
                if (shown < 1e-5)
                {
                    discard;
                }

                depth = DepthAt(away);
                float light = Limited(low.x);

                // The near camera, whose stretch ends where the far camera's starts: only what is left
                // up to the limit after the far camera's light, as if one camera drew both.
                if (_LightLimit > 0.0 && _PlumeRange.x <= 0.0 && _PlumeRange.y < 1e29)
                {
                    float past = LowSmooth(_FarLow, _FarLow_TexelSize.zw, uv).x;
                    light = Limited(low.x + past) - Limited(past);
                }

                #ifndef PLUME_CRAFT
                return Finish(light, low.z, hue);
                #else
                if (!split)
                {
                    return Finish(light, low.z, hue);
                }

                // This box's layer: the gas between two planes. Counted from the camera, so over a craft
                // stands what the gas in front of it gives; all layers together are what one gave.
                float3 z = i.planes;
                float3 reach = i.reach;
                int layer = (int)round(i.row);
                int last = (int)round(_Crafts);
                float3 front = LowSmooth(_Front, _Low_TexelSize.zw, uv).rgb;
                float a = layer == 0 ? 0.0 : saturate(front[max(layer - 1, 0)] / shown);
                float b = layer == last ? 1.0 : saturate(front[min(layer, 2)] / shown);
                if (b - a < 1e-4)
                {
                    discard;
                }

                float nearer = layer == 0 ? 0.0 : z[max(layer - 1, 0)] + reach[max(layer - 1, 0)];
                float further = z[min(layer, 2)] - reach[min(layer, 2)];
                // At the middle of all the gas, as without splitting, as far as the craft either side allow: a craft it isn't
                // split at (the one making the plume) stays on the right side of it.
                float at = layer == last ? max(away, nearer) : max(min(away, further), nearer);
                depth = DepthAt(max(at, _ProjectionParams.y));
                float lightA = a <= 0.0 ? 0.0 : min(Limited(low.x * a), light);
                float lightB = b >= 1.0 ? light : min(Limited(low.x * b), light);
                float most = max(_SmokeColour.a, 0.01);
                float left = lerp(LeftAt(length(_Engine.xyz - _WorldSpaceCameraPos) - _Engine.w), 1.0, _EngineGone);
                float hideA = left * most * (1.0 - exp(-low.z * a / most));
                float hideB = left * most * (1.0 - exp(-low.z * b / most));
                float clear = 1.0 / max(1.0 - hideA, 0.02);
                return clear * float4(left * _Color.rgb * hue * _PlumeTint.rgb * (lightB - lightA) * SHOWN + _SmokeColour.rgb * _PlumeTint.rgb * (hideB - hideA), hideB - hideA);
                #endif
            }

            // Keeps the part of the line of sight where from + rate × t >= 0.
            void CutAt(float from, float rate, inout float t0, inout float t1)
            {
                if (abs(rate) < 1e-7)
                {
                    t1 = from >= 0.0 ? t1 : t0;
                }
                else if (rate > 0.0)
                {
                    t0 = max(t0, -from / rate);
                }
                else
                {
                    t1 = min(t1, -from / rate);
                }
            }

            // planes: also adds up, in front, what shows in front of each craft's plane.
            float4 Plume(v2f i, bool insideOnly, bool planes, out float3 front)
            {
                front = 0.0;
                bool fill = _PlumeFill.x > 0.0;
                float fine = fill ? _PlumeFill.w : 1.0;   // times as many samples, each that much shorter
                float2 screen = fill ? _PlumeFill.xy : _ScreenParams.xy;
                Piece k = ReadPiece(round(i.row));
                #ifdef PLUME_EDDIES
                k.steps *= Ring(0.5 * k.n, k.row + 2.0, k.n).z < 0.0 ? 1.25 / EDDY_STEP : 1.0;
                #endif
                k.steps = min(k.steps * fine, (float)HARD_STEPS);
                float3 ro = fill ? _PlumeEye.xyz : _WorldSpaceCameraPos;
                float3 rd = normalize(i.worldPos - ro);

                // The line of sight within the piece's box (PlumePieces.AddBox builds the same box).
                float3 rel = ro - k.origin;
                float3 o = float3(dot(rel, k.d), dot(rel, k.e1), dot(rel, k.e2));
                float3 dv = float3(dot(rd, k.d), dot(rd, k.e1), dot(rd, k.e2));
                float3 inv = 1.0 / (abs(dv) > 1e-8 ? dv : 1e-8);
                float3 ta = (k.lo - o) * inv;
                float3 tb = (k.hi - o) * inv;
                float3 tmin = min(ta, tb);
                float3 tmax = max(ta, tb);
                float t0 = max(max(tmin.x, tmin.y), tmin.z);
                float t1 = min(min(tmax.x, tmax.y), tmax.z);

                // The near-side pass draws the boxes the camera is outside of, the far-side pass
                // those it is inside of (they have no near side then): each box once, and its
                // depth-tested side lets the planet or craft in front hide it.
                bool inside = all(o >= k.lo) && all(o <= k.hi);
                if (inside != insideOnly)
                {
                    discard;
                }

                // Joints: exactly up to the plane shared with the neighbouring piece. Testing each sample
                // instead lost the whole step across it, a different part of one for every pixel: dots.
                if (k.hasStart > 0.5)
                {
                    CutAt(dot(ro - k.first, k.startPlane), dot(rd, k.startPlane), t0, t1);
                }

                if (k.hasEnd > 0.5)
                {
                    CutAt(-dot(ro - k.last, k.endPlane), -dot(rd, k.endPlane), t0, t1);
                }

                t0 = max(t0, 0.0);
                if (t1 <= t0)
                {
                    discard;
                }

                // This camera's stretch of the line of sight (PlumeManager.OnPreRenderCamera):
                // view depth _PlumeRange.x to .y. Each camera marches only its own stretch, exactly
                // from end to end, so the near and far cameras together cover the line once.
                float3 forward = -UNITY_MATRIX_V[2].xyz;
                float along = max(dot(rd, forward), 1e-4);
                t0 = max(t0, _PlumeRange.x / along);
                t1 = min(t1, _PlumeRange.y / along);
                if (t1 <= t0)
                {
                    discard;
                }

                // A per-pixel offset for the first step (interleaved gradient noise), and a fixed
                // one per piece, so the sampling patterns of overlapping pieces don't line up.
                float2 pixel = i.screenPos.xy / max(i.screenPos.w, 1e-6) * screen;
                float jitter = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))) + k.offset);
                #ifdef PLUME_EDDIES
                if (fill)
                {
                    // The billows are finer than the steps, so every pixel misses others: the noise showed as a grid. Four
                    // evenly spread offsets in each two by two pixels instead, which LowSmooth averages (_LowEven), all four moved a
                    // little for each pixel: exactly the same four everywhere left faint regular stripes.
                    float2 odd = fmod(floor(pixel), 2.0);
                    jitter = frac(0.25 * (jitter + 2.0 * odd.x + 3.0 * odd.y - 4.0 * odd.x * odd.y) + k.offset);
                }
                #endif


                float maxDt = (t1 - t0) / (MIN_STEPS * fine);
                // A pixel's width per metre of distance (the thin parts are never thinner).
                float pixelAngle = 2.0 / (screen.y * abs(fill ? _PlumeFill.z : UNITY_MATRIX_P[1][1]));
                float dens;
                float smoke;
                float Rhere;
                float empty;
                float across1;
                Thin th;
                Gas(k, ro + rd * t0, 0.0, rd, pixelAngle * t0, dens, smoke, Rhere, empty, across1, th);
                float dt = min(max(STEP_SHARE / fine * Rhere, empty), maxDt);
                float previous = dt;
                float t = t0 + jitter * dt;
                float sum = 0.0;
                float hidden = 0.0;   // smoke crossed
                float moment = 0.0;   // what shows × distance
                float3 planeAt = 1e30;
                #ifdef PLUME_CRAFT
                if (planes)
                {
                    planeAt = PlanesAt(ro, rd, i.planes, i.reach);
                }
                #endif

                float viewShare = VIEW_SHARE * min(1.0, VIEW_ZOOM / abs(fill ? _PlumeFill.z : UNITY_MATRIX_P[1][1]));
                float densBefore = dens;
                float smokeBefore = smoke;
                int steps = (int)k.steps;
                int net = max(2, (int)(NET_SHARE * k.steps));
                Thin before = th;
                float tBefore = t0;
                #ifdef PLUME_EDDIES
                bool jumped = empty >= dt;
                #endif

                // One sample more than steps: it closes the last stretch of the thin parts, exactly
                // at the end of the line, so none is lost or counted twice at the cameras' split.
                [loop]
                for (int s = 0; s <= HARD_STEPS; s++)
                {
                    if (s > steps)
                    {
                        break;
                    }

                    t = min(t, t1);
                    Gas(k, ro + rd * t, previous, rd, pixelAngle * t, dens, smoke, Rhere, empty, across1, th);
                    // The gas inside changes along the step (near the nozzle it thins fast): the mean
                    // of both ends. One end's value for the whole step made the result depend on where
                    // each pixel's samples fall: a grid of dots.
                    float crossed = Between(before, th, t - tBefore) + 0.5 * (densBefore + dens) * (t - tBefore);
                    sum += crossed;
                    float smoked = 0.5 * (smokeBefore + smoke) * (t - tBefore);
                    hidden += smoked;
                    if (planes)
                    {
                        #ifdef PLUME_ONE
                        front.x += (crossed + smoked / SHOWN) * saturate((planeAt.x - tBefore) / max(t - tBefore, 1e-6));
                        #else
                        front += (crossed + smoked / SHOWN) * saturate((planeAt - tBefore) / max(t - tBefore, 1e-6));
                        #endif
                    }

                    moment += (crossed + smoked / SHOWN) * 0.5 * (t + tBefore);
                    if (s == steps || t >= t1)
                    {
                        break;
                    }

                    dt = min(max(STEP_SHARE / fine * Rhere, empty), maxDt);
                    // Coarser further from the camera; the last steps always cover the rest of the
                    // path, so no ray stops short.
                    dt = max(dt, min(viewShare * t, across1) / fine);
                    #ifdef PLUME_EDDIES
                    // A jump over empty space ends at the same place for every pixel: their samples would lie at the same depths
                    // from there on, which showed as rings in the turbulence. The first step in the gas spreads them again.
                    bool jump = empty >= dt;
                    if (jumped && !jump)
                    {
                        dt *= 0.1 + 0.9 * jitter;
                    }

                    jumped = jump;
                    #endif
                    int left = steps - 1 - s;
                    if (left > 0 && left <= net)
                    {
                        dt = max(dt, (t1 - t) / left);
                    }

                    dt = min(dt, t1 - t);
                    densBefore = dens;
                    smokeBefore = smoke;
                    before = th;
                    tBefore = t;
                    t += dt;
                    previous = dt;
                }

                // The colour of the sunlight where most of what shows lies on this line of sight.
                float dusk = 0.0;
                if (_DuskSun.w > 0.0 && sum > 1e-6)
                {
                    float3 middle = ro + rd * (moment / (sum + hidden / SHOWN));
                    dusk = sum * Dusk(middle) * Ring(IndexOf(k, dot(middle - k.origin, k.d)), k.row + 7.0, k.n).w;
                }

                // Filling: only the gas; the colour comes when it is shown.
                if (fill)
                {
                    return float4(sum, (moment * along - DepthFrom(ro) * (sum + hidden / SHOWN)) / DEPTH_UNIT, hidden, dusk);
                }

                return Finish(Limited(sum), hidden, _DuskSun.w > 0.0 ? Hue(dusk / max(sum, 1e-6)) : 1.0);
            }

            float4 fragNear(v2f i, out float depth : SV_Depth) : SV_Target
            {
                depth = saturate(i.pos.z);
                if (_PlumeShow > 1.5)
                {
                    return SpotLight(i, depth);
                }

                if (_PlumeShow > 0.5)
                {
                    return Show(i, false, depth);
                }

                float3 front;
                return Plume(i, false, false, front);
            }

            float4 fragInside(v2f i, out float depth : SV_Depth) : SV_Target
            {
                depth = saturate(i.pos.z);
                if (_PlumeShow > 1.5)
                {
                    return SpotLight(i, depth);
                }

                if (_PlumeShow > 0.5)
                {
                    return Show(i, true, depth);
                }

                float3 front;
                return Plume(i, true, false, front);
            }

            #ifdef PLUME_CRAFT
            void fragFillNear(v2f i, out float4 low : SV_Target0, out float4 front : SV_Target1)
            {
                front = 0.0;
                low = Plume(i, false, true, front.xyz);
            }

            void fragFillInside(v2f i, out float4 low : SV_Target0, out float4 front : SV_Target1)
            {
                front = 0.0;
                low = Plume(i, true, true, front.xyz);
            }
            #endif
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        // The near sides of boxes the camera is outside of.
        Pass
        {
            // Adds light and hides (alpha) what is behind the smoke; the screen's own alpha stays.
            Blend One OneMinusSrcAlpha, Zero One
            ZWrite Off
            ZTest LEqual
            // Depth clamp instead of clipping at the camera's near and far planes: Juno splits the
            // view between two cameras at about 10 km, and a box face cut off by either camera's
            // plane left pixels that neither camera marched. Plume() limits the march itself.
            ZClip False
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragNear
            #pragma multi_compile_local _ PLUME_CRAFT
            #pragma multi_compile _ PLUME_EDDIES
            #pragma multi_compile _ PLUME_WALL
            #pragma target 3.5
            ENDCG
        }

        // The far sides of boxes the camera is inside of.
        Pass
        {
            // Adds light and hides (alpha) what is behind the smoke; the screen's own alpha stays.
            Blend One OneMinusSrcAlpha, Zero One
            ZWrite Off
            ZTest LEqual
            // Depth clamp instead of clipping at the camera's near and far planes: Juno splits the
            // view between two cameras at about 10 km, and a box face cut off by either camera's
            // plane left pixels that neither camera marched. Plume() limits the march itself.
            ZClip False
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragInside
            #pragma multi_compile_local _ PLUME_CRAFT
            #pragma multi_compile _ PLUME_EDDIES
            #pragma multi_compile _ PLUME_WALL
            #pragma target 3.5
            ENDCG
        }

        // Filling with craft in the plume: two textures at once. Never drawn by the camera itself (its own tag).
        Pass
        {
            Tags { "LightMode" = "PlumeFill" }
            Blend One One
            ZWrite Off
            ZTest Always
            ZClip False
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragFillNear
            #pragma multi_compile_local _ PLUME_ONE
            #pragma multi_compile_local PLUME_CRAFT
            #pragma multi_compile _ PLUME_EDDIES
            #pragma multi_compile _ PLUME_WALL
            #pragma target 3.5
            ENDCG
        }

        // Filling with craft in the plume: two textures at once. Never drawn by the camera itself (its own tag).
        Pass
        {
            Tags { "LightMode" = "PlumeFill" }
            Blend One One
            ZWrite Off
            ZTest Always
            ZClip False
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragFillInside
            #pragma multi_compile_local _ PLUME_ONE
            #pragma multi_compile_local PLUME_CRAFT
            #pragma multi_compile _ PLUME_EDDIES
            #pragma multi_compile _ PLUME_WALL
            #pragma target 3.5
            ENDCG
        }

        // Filling without craft in the plume: all four numbers add up. The near sides of the pieces' boxes...
        Pass
        {
            Tags { "LightMode" = "PlumeFill" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            // Depth clamp instead of clipping at the camera's near and far planes: Juno splits the
            // view between two cameras at about 10 km, and a box face cut off by either camera's
            // plane left pixels that neither camera marched. Plume() limits the march itself.
            ZClip False
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragNear
            #pragma multi_compile _ PLUME_EDDIES
            #pragma multi_compile _ PLUME_WALL
            #pragma target 3.5
            ENDCG
        }

        // ...and the far sides of those the camera is inside of.
        Pass
        {
            Tags { "LightMode" = "PlumeFill" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            // Depth clamp instead of clipping at the camera's near and far planes: Juno splits the
            // view between two cameras at about 10 km, and a box face cut off by either camera's
            // plane left pixels that neither camera marched. Plume() limits the march itself.
            ZClip False
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragInside
            #pragma multi_compile _ PLUME_EDDIES
            #pragma multi_compile _ PLUME_WALL
            #pragma target 3.5
            ENDCG
        }
    }
}
