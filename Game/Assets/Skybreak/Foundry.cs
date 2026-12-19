using UnityEngine;

namespace Skybreak
{
    public static partial class Arena
    {
        sealed partial class Station
        {
            // Menu in arena space: (-5.7, 4.25, -13.55) toward (-4.82, 6.08, 1.6), vertical FOV 62.
            Vector3[] Foundry()
            {
                FoundryKiln();
                Finish("17 / Hot blast furnace");
                FoundryBridge();
                Finish("17 / Casting bridge");
                FoundryShed();
                Finish("17 / Crane runways");

                for (int s = -1; s <= 1; s += 2)
                {
                    FoundryWall(s, false);
                    FoundryWall(s, true);
                    FoundryBlower(s);
                    FoundryPress(V(15.6f * s, 0, 12.6f), 0, true);
                    FoundryPress(V(15.6f * s, 0, -12.6f), 180, true);
                    Finish(s < 0 ? "17 / West air plant" : "17 / East air plant");
                }

                // Offset feed lines. The low cars can be vaulted, the dies cannot.
                FoundryPress(V(-9.2f, 0, -7.65f), -90, false);
                FoundryPress(V(8.25f, 0, -6.5f), 90, false);
                FoundryRack(V(1.9f, 0, -11.8f), 0, 4.4f, true);
                FoundryRack(V(-4.9f, 0, -8.7f), 0, 3.25f, false);
                FoundryRack(V(4.6f, 0, -4.95f), 90, 3.2f, false);
                FoundryRack(V(-9.4f, 0, -12.6f), 0, 3.6f, true);
                FoundryRack(V(10.0f, 0, -13.6f), 0, 4.2f, true);
                FoundryRack(V(-9.65f, 0, .35f), 90, 5.25f, true);
                FoundryRack(V(9.1f, 0, 1.5f), 0, 5.5f, true);
                FoundryRack(V(-6.4f, 0, 2.55f), 0, 3.3f, false);
                FoundryRack(V(13.25f, 0, -2.45f), 90, 3.1f, false);
                Finish("17 / Billet transfer");

                FoundryRack(V(-1.1f, 0, 13.65f), 0, 5.6f, true);
                FoundryRack(V(-9.1f, 0, 13.65f), 0, 4.75f, true);
                FoundryRack(V(8.6f, 0, 13.55f), 0, 4.4f, false);
                FoundryRack(V(5.35f, 0, 16.7f), 90, 4.35f, true);
                Finish("17 / Cooling yard");

                // Generate converts these arena-local feet to world space once.
                return new[] {
                    V(-20.7f, 0, 15.95f), V(-6.5f, 0, 16.9f),
                    V(2.8f, 0, 16.75f), V(20.2f, 0, 15.5f), V(21.55f, 0, 5.25f),
                    V(-20.25f, 0, -17.1f), V(-3.55f, 0, -16.8f),
                    V(8.2f, 0, -15.9f), V(20.4f, 0, -17.05f), V(-21.55f, 0, -5.25f)
                };
            }

            // Radii are measured to flats. Every section has a face parallel to the apron edge.
            void FoundryDrum(int c, Vector3 foot, float height, float lower, float upper,
                             int sides = 12, bool cap = false, bool underside = false)
            {
                float step = 2 * Mathf.PI / sides, correction = 1 / Mathf.Cos(step * .5f);
                Vector3 top = foot + Up * height;
                for (int n = 0; n < sides; n++)
                {
                    Vector3 a = Rad((n - .5f) * step) * correction;
                    Vector3 b = Rad((n + .5f) * step) * correction;
                    Vector3 lo = foot + a * lower, hi = top + a * upper, next = top + b * upper;
                    Quad(c, lo, hi, next, foot + b * lower);
                    if (cap)
                        Surface(c).Face(c, origin + frame * top, origin + frame * next,
                                        origin + frame * hi, origin, true);
                    if (underside)
                        Surface(c).Face(c, origin + frame * foot, origin + frame * lo,
                                        origin + frame * (foot + b * lower), origin, true);
                }
            }

            // A shared cross-section at each mitre closes the bends without overlapping tubes.
            void FoundryPipe(int paint, float radius, Vector3 normal, params Vector3[] path)
            {
                const int sides = 10;
                Vector3 tangent = (path[1] - path[0]).normalized;
                Vector3 prev = Vector3.Cross(normal, tangent);
                for (int k = 1; k < path.Length; k++)
                {
                    Vector3 a = path[k - 1], b = path[k];
                    Vector3 next = k + 1 < path.Length ? (path[k + 1] - b).normalized : tangent;
                    Vector3 bend = Vector3.Cross(normal, (tangent + next).normalized);
                    bend /= Vector3.Dot(bend, Vector3.Cross(normal, tangent));
                    for (int j = 0; j < sides; j++)
                    {
                        Vector3 u = Rad(j * (2 * Mathf.PI / sides)) * radius;
                        Vector3 v = Rad((j + 1) * (2 * Mathf.PI / sides)) * radius;
                        Quad(paint, a + normal * u.x + prev * u.z, b + normal * u.x + bend * u.z,
                                    b + normal * v.x + bend * v.z, a + normal * v.x + prev * v.z);
                    }
                    HullBox(origin + frame * ((a + b) * .5f),
                        V(radius * 1.78f, (a - b).magnitude + .08f, radius * 1.78f),
                        frame * Quaternion.FromToRotation(Up, b - a));
                    prev = bend;
                    tangent = next;
                }
            }

            void FoundryOctagon(float bottom, float height, float flat)
            {
                // Four strips spanning opposite flats exactly fill a regular octagon.
                float w = 2 * flat * .41421356f;
                for (int i = 0; i < 4; ++i)
                    HullBox(V(0, bottom + height * .5f, 0), V(w, height, flat * 2), Turn(i * 45));
            }

            void FoundryKiln()
            {
                Set(Vector3.zero);
                FoundryOctagon(0, 3.23f, 3.2f);
                Contact(0, 0, 6.4f, 2.65f);
                FoundryOctagon(3.23f, 3.55f, 3.4f);
                FoundryOctagon(6.78f, 1.28f, 3.12f);
                FoundryOctagon(8.06f, 1.62f, 2.15f);
                FoundryDrum(Ink, Vector3.zero, .37f, 3.23f, 3.23f, 8);
                FoundryDrum(Hull, Up * .37f, 2.56f, 3.07f, 3.07f, 8);
                FoundryDrum(Steel, Up * 2.93f, .3f, 3.07f, 3.44f, 8);
                FoundryDrum(Ink, Up * 3.23f, .25f, 3.44f, 3.44f, 8);
                FoundryDrum(Rust, Up * 3.48f, 2.89f, 3.44f, 3.27f, 8);
                FoundryDrum(Gold, Up * 6.37f, .14f, 3.27f, 3.46f, 8);
                FoundryDrum(Hull, Up * 6.51f, .33f, 3.46f, 3.46f, 8);
                FoundryDrum(Ink, Up * 6.84f, .42f, 3.46f, 3.18f, 8);
                FoundryDrum(Orange, Up * 7.26f, .19f, 3.18f, 3.1f, 8);
                FoundryDrum(Steel, Up * 7.45f, 1.85f, 3.1f, 1.56f, 8);
                FoundryDrum(Ink, Up * 9.3f, .38f, 1.56f, 1.56f, 8, true);

                for (int i = 0; i < 8; i++)
                {
                    Set(Vector3.zero, 45 * i);
                    // Dark cast surround and a narrow incandescent inspection slit.
                    Box(Ink, 0, 1.62f, -3.088f, 2.17f, 2.38f, .086f, .035f);
                    Box(Rust, 0, 1.55f, -3.145f, 1.88f, .78f, .055f);
                    Box(Orange, 0, 1.57f, -3.18f, 1.73f, .49f, .026f);
                    Box(Red, 0, 1.6f, -3.2f, 1.6f, .25f, .024f);
                    Box(Lamp, 0, 1.54f, -3.216f, 1.43f, .085f, .016f);
                    for (int j = -1; j <= 1; j++)
                    {
                        Box(Hull, j * .58f, 1.55f, -3.193f, .074f, .93f, .097f);
                        Box(Steel, 0, .73f + j * .146f, -3.155f, 1.62f, .079f, .082f);
                    }
                    Box(Orange, 0, 2.41f, -3.15f, 1.83f, .46f, .10f);
                    for (int j = -2; j <= 2; ++j)
                        Box(Ink, j * .34f, 2.41f, -3.206f, .16f, .41f, .025f,
                            tilt: Quaternion.Euler(0, 0, -26));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Box(Steel, s * 1.118f, 1.64f, -3.127f, .198f, 2.68f, .18f, .03f);
                        Beam(Ink, V(s * 1.28f, 3.43f, -3.46f), V(s * 1.23f, 6.48f, -3.32f), .17f, .22f);
                    }
                    if ((i & 1) == 0)
                    {
                        Box(Ink, 0, 4.98f, -3.4f, 2.3f, 2.64f, .21f, bevel: .08f, lip: .035f);
                        Panel("FOUNDRY", Gold, Ink, 0, 5.92f, -3.548f, 2.14f, .52f, .08f, 5);
                        FoundryNumber();
                    }
                    else
                    {
                        Box(Hull, 0, 4.91f, -3.365f, 2.1f, 2.37f, .22f, bevel: .08f, lip: .035f);
                        for (int j = -2; j <= 2; j++)
                        {
                            Box(Ink, j * .37f, 4.91f, -3.49f, .235f, 2.09f, .087f);
                            Box(Orange, j * .37f, 4.91f, -3.542f, .098f, 1.83f, .035f);
                        }
                    }
                    Box(Rust, 0, 7.05f, -3.34f, 1.95f, .22f, .29f);
                    Beam(Hull, V(0, 7.42f, -3.13f), V(0, 9.39f, -1.54f), .26f, .22f);
                }

                // Cast collar, an insulated feed and expansion joints around the hood.
                Set(Vector3.zero);
                Ring(Rust,7.72f,3.20f,.29f,.18f,32);
                Ring(Ink,7.88f,3.08f,.38f,.21f,32);
                Ring(Gold,8.06f,3.02f,.32f,.086f,32);
                for (int j=0;j<8;j++)
                {
                    Set(Vector3.zero,j*45);
                    for (int s=-1;s<=1;s+=2)
                    {
                        float x=s*.85f;
                        Strut(Hull,V(x,.44f,-3.174f),V(x,.97f,-3.174f),.105f,.095f);
                        Strut(Gold,V(x,.78f,-3.176f),V(x,.88f,-3.176f),.123f,.123f);
                        Strut(Edge,V(x,2.84f,-3.338f),V(x,3.40f,-3.338f),.096f,.13f);
                        Strut(Rust,V(x,3.25f,-3.338f),V(x,3.36f,-3.338f),.16f,.16f);
                    }
                    Box(Ink,0,2.057f,-3.175f,2.01f,.119f,.23f,.034f,lip:.024f);
                    Box(Gold,0,1.052f,-3.206f,1.94f,.08f,.175f,.022f,lip:.018f);
                    for (int n=-1;n<=1;n+=2)
                        Box(Steel,n*.928f,1.545f,-3.186f,.13f,1.03f,.194f,.045f,lip:.033f);
                }

                // Three carbon electrodes through the tapered extraction hood.
                Set(Vector3.zero);
                for (int i = 0; i < 3; ++i)
                {
                    Vector3 basePoint = Rad((i * 120 - 36) * Mathf.Deg2Rad) * .88f;
                    float end = 11.85f + i * .59f;
                    FoundryDrum(Hull, basePoint + Up * 9.66f, end - 9.66f, .41f, .41f);
                    FoundryDrum(Rust, basePoint + Up * 9.68f, .78f, .55f, .47f);
                    FoundryDrum(Gold, basePoint + Up * 10.46f, .14f, .47f, .47f, cap: true);
                    FoundryDrum(Pale, basePoint + Up * (end - .7f), .32f, .43f, .43f, cap: true, underside: true);
                    FoundryDrum(Ink, basePoint + Up * end, .18f, .48f, .48f, 12, true, true);
                    Solid(basePoint.x, (end + 9.86f) * .5f, basePoint.z, .75f, end - 9.5f, .75f);
                }
            }

            // Cut-metal numerals. The shared stencil atlas has no glyph for seven.
            void FoundryNumber()
            {
                const float z = -3.524f;
                Box(White, -.49f, 4.71f, z, .30f, 1.51f, .065f);
                Box(White, -.69f, 5.32f, z, .1f, .29f, .065f);
                Box(White, -.49f, 3.85f, z, .72f, .21f, .065f);
                Box(White, .42f, 5.32f, z, .99f, .29f, .065f);
                Beam(White, V(.746f, 5.216f, z + .006f), V(.22f, 3.79f, z + .006f), .30f, .065f);
            }

            void FoundryBridge()
            {
                Vector3 center = V(0, 0, 7.8f);
                Set(center);
                Solid(0, 2.54f, 0, 9.6f, .42f, 3.6f);
                Box(Hull, 0, 2.47f, 0, 9.6f, .28f, 3.58f);
                Box(Edge, 0, 2.68f, 0, 9.6f, .14f, 3.6f);
                for (int j = -3; j <= 3; j++)
                {
                    Box(Steel, j, 2.304f, 0, .21f, .09f, 3.52f);
                    Solid(j, 2.304f, 0, .21f, .09f, 3.52f);
                }

                for (int side = 0; side < 2; ++side)
                {
                    Set(center, side * 180);
                    Panel("CAST", Ink, Gold, 0, 2.53f, -1.858f, 1.94f, .32f, .10f);
                    Box(Orange, 2.84f, 2.48f, -1.804f, 3.6f, .21f, .075f);
                    Box(Orange, -2.84f, 2.48f, -1.804f, 3.6f, .21f, .075f);
                    Solid(1.96f, 3.17f, -1.47f, 3.37f, .84f, .66f);
                    Box(Hull, 1.96f, 3.10f, -1.47f, 3.37f, .70f, .66f, bevel: .105f);
                    Box(Gold, 1.96f, 3.52f, -1.47f, 3.37f, .14f, .66f, bevel: .105f, lip: .04f);
                    Box(Steel, 1.96f, 3.1f, -1.817f, 2.64f, .33f, .07f);
                    Box(Lamp, 1.96f, 3.1f, -1.863f, 1.6f, .065f, .036f);

                    // The sloped collider's buried heel fits inside this solid pier.
                    Solid(4.15f, 1.165f, 0, 1.30f, 2.33f, 3.6f);
                    Box(Steel, 4.15f, 1.165f, 0, 1.30f, 2.33f, 3.6f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Rust, 4.15f, 1.17f, k * 1.82f, .95f, 2.20f, .07f);
                        Box(Gold, 4.15f, 1.17f, k * 1.868f, .18f, 1.95f, .04f);
                        Box(Ink, 3.48f, 1.165f, k * 1.44f, .067f, 2.30f, .41f);
                        Box(Lamp, 3.436f, 1.53f, k * 1.44f, .043f, 1.32f, .074f);
                    }
                    FoundrySlope();
                }
            }

            void FoundrySlope()
            {
                const float rise = 2.75f, run = 7;
                float length = Mathf.Sqrt(run * run + rise * rise);
                Quaternion slope = Quaternion.Euler(0, 0, -Mathf.Atan2(rise, run) * Mathf.Rad2Deg);
                Vector3 mid = P(8.3f, rise * .5f, 0);
                HullBox(mid - frame * slope * Up * 1.5f, V(length, 3, 3.6f), frame * slope);
                Contact(mid.x, mid.z, run, 3.6f);

                // The stripes are adjacent parts of the actual slope surface.
                float[] cuts = { -1.8f, -1.66f, -1.42f, -1.33f, 1.33f, 1.42f, 1.66f, 1.8f };
                int[] paint = { Hull, Gold, Ink, Edge, Ink, Gold, Hull };
                for (int j = 0; j < paint.Length; j++)
                    Quad(paint[j], V(4.8f, rise, cuts[j]), V(4.8f, rise, cuts[j + 1]),
                                   V(11.8f, 0, cuts[j + 1]), V(11.8f, 0, cuts[j]));
                for (int k = -1; k <= 1; k += 2)
                {
                    Vector3 heel = P(4.8f, 0, k * 1.8f), top = P(4.8f, rise, k * 1.8f);
                    Vector3 toe = P(11.8f, 0, k * 1.8f);
                    Surface(Hull).Face(Hull, heel, k < 0 ? top : toe, k < 0 ? toe : top, heel, true);
                    for (int j = 0; j < 5; j++)
                    {
                        float h = 2.19f - j * .41f;
                        Box(Steel, 5.36f + j * 1.04f, h * .5f, k * 1.814f, .185f, h, .074f);
                    }
                }
            }

            void FoundryTruss(Vector3 pos, float yaw, float length, int bays)
            {
                Set(pos, yaw);
                float span = length / bays;
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Ink, 0, k * .70f, 0, length, .22f, .54f);
                    Box(Steel, 0, k * .88f, 0, length + .05f, .14f, .72f);
                }
                for (int j = 0; j < bays; j++)
                {
                    float x = -.5f * length + j * span;
                    float y = (j & 1) == 0 ? -.61f : .61f;
                    Beam(Hull, V(x, y, 0), V(x + span, -y, 0), .21f, (j & 1) == 0 ? .34f : .28f);
                    if (j > 0 && (j & 1) == 0)
                    {
                        Box(Rust, x, 0, 0, .20f, 1.46f, .45f);
                        Box(Gold, x, -.923f, 0, .62f, .11f, .77f);
                    }
                }
            }

            void FoundryShed()
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    FoundryTruss(V(0, 8.65f, s * 12.6f), 0, 30.1f, 16);
                    FoundryTruss(V(s * 15.6f, 9.24f, 0), 90, 24.1f, 12);
                    Set(V(0, 0, s * 12.6f), s < 0 ? 180 : 0);
                    // Twin festoon cables disappear into the runway bearings at either end.
                    Box(Rust, 0, 7.58f, -.1f, 30.24f, .22f, .22f);
                    Box(Edge, 0, 7.59f, .24f, 30.24f, .17f, .17f);
                    for (int j = -2; j <= 2; j++)
                    {
                        Box(Hull, 5.2f * j, 7.48f, 0, 1.97f, .21f, .84f);
                        Box(Lamp, 5.2f * j, 7.357f, 0, 1.72f, .064f, .58f);
                    }
                }
                // A parked lifting magnet above the north cooling yard.
                Set(V(-7.65f, 0, 12.6f));
                Box(Ink, 0, 8.04f, 0, 3.45f, .75f, 1.52f, bevel: .18f, lip: .065f, underside: true);
                Box(Orange, 0, 7.32f, 0, 2.87f, .73f, 1.49f, bevel: .14f, lip: .055f, underside: true);
                Panel("LIFT", Gold, Ink, 0, 7.32f, -.832f, 1.81f, .47f, .105f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Hull, k * 1.03f, 6.82f, 0, .47f, .32f, .67f);
                    Beam(Ink, V(k * 1.03f, 6.69f, 0), V(k * .44f, 5.06f, 0), .085f, .085f);
                }
                FoundryDrum(Ink, Up * 4.68f, .46f, 1.08f, .53f, cap: true);
                FoundryDrum(Gold, Up * 4.49f, .19f, 1.08f, 1.08f);
                FoundryDrum(Hull, Up * 4.31f, .18f, 1.08f, 1.08f, underside: true);
                Box(Hull, 0, 4.36f, 0, 1.66f, .16f, 1.66f, .39f);
                Solid(0, 4.66f, 0, 1.84f, .72f, 1.84f);
            }

            void FoundryWall(int sign, bool side)
            {
                int yaw = (side ? 90 : 0) + (sign > 0 ? 0 : 180);
                Set(Vector3.zero, yaw);
                float edge = side ? 24 : 20;
                int bays = side ? 10 : 12;
                float span = side ? 38.97f : 48;
                // Raise the sill around all four runs, including the ends of the flank lanes.
                Solid(0, 2.69f, edge - .25f, side ? 39 : 48, 2.10f, .5f);
                Box(Glass, 0, 2.485f, edge - .23f, span, 1.69f, .42f);
                Box(Hull, 0, 3.535f, edge - .25f, span, .41f, .53f, bevel: .12f, lip: .06f);
                Box(Rust, 0, 2.03f, edge - .46f, span - .14f, .12f, .11f);
                for (int j = 1; j < bays; j++)
                {
                    float x = j * 4 - bays * 2;
                    Box(Steel, x, 2.485f, edge - .39f, .25f, 1.63f, .32f);
                    Box(Trim, x + 1.98f, 3.10f, edge - .453f, 3.68f, .16f, .068f);
                }
                for (int k = -1; k <= 1; k += 2)
                {
                    if (side)
                    {
                        Set(V(sign * 23.41f, 0, k * 19.41f));
                        Solid(0, 1.96f, 0, .92f, 3.92f, .92f);
                        Box(Steel, 0, 1.96f, 0, .92f, 3.92f, .92f, bevel: .14f, lip: .06f);
                        Box(Gold, 0, 3.23f, 0, .99f, .27f, .99f, .08f);
                        FoundryReturn(V(sign * 21.62f, 0, k * 7.72f), yaw);
                    }
                    else
                        FoundryReturn(V(k * 12.08f, 0, sign * 17.75f), yaw);
                }
                if (!side) FoundryReturn(V(sign > 0 ? -1.75f : 1.65f, 0, sign * 17.75f), yaw);
            }

            void FoundryReturn(Vector3 pos, int yaw)
            {
                Set(pos, yaw);
                float depth = Mathf.Abs(pos.x) > 20 ? 3.76f : 3.5f;
                float front = -.5f * depth;
                Solid(0, 1.92f, 0, 1.86f, 3.84f, depth);
                Box(Hull, 0, 1.83f, 0, 1.86f, 3.66f, depth, bevel: .145f, lip: .045f);
                Box(Edge, 0, 3.75f, 0, 1.88f, .18f, depth, bevel: .145f, lip: .055f);
                Box(Rust, 0, 1.74f, front - .016f, 1.48f, 3.26f, .086f);
                Box(Ink, 0, 2.1f, front - .07f, 1.18f, 1.61f, .067f);
                for (int j = 0; j < 5; ++j)
                    Box(Steel, 0, 1.52f + .29f * j, front - .10f, 1.07f, .16f, .11f);
                Box(Lamp, 0, 3.13f, front - .073f, .95f, .074f, .091f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Steel, k * .93f, 1.63f, -.05f, .066f, 2.82f, depth - .53f);
                    Box(Gold, k * .97f, 1.63f, -.93f, .055f, 2.54f, .22f);
                }
            }

            void FoundryBlower(int sign)
            {
                Vector3 pos = V(sign * 17.75f, 0, 0);
                int yaw = 90 * sign;
                Set(pos, yaw);
                Solid(0, 1.95f, 0, 6.8f, 3.9f, 4.4f);
                Box(Ink, 0, .23f, 0, 6.8f, .46f, 4.4f, bevel: .19f, lip: .065f);
                Box(Steel, 0, 2.04f, .065f, 6.73f, 3.16f, 4.22f, bevel: .14f, lip: .05f);
                Box(Hull, 0, 3.76f, 0, 6.8f, .28f, 4.4f, bevel: .18f, lip: .065f, underside: true);
                Box(Ink, 0, 1.95f, -2.069f, 6.23f, 2.74f, .11f);
                Panel("BLOWER", Gold, Ink, 0, 3.44f, -2.17f, 2.35f, .38f, .15f, 6);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Orange, k * 3.19f, 2, -.1f, .31f, 3.23f, 4.15f, .04f);
                    Box(Gold, k * 3.36f, 2.79f, 0, .106f, .34f, 3.81f);
                    Box(Hull, k * 3.375f, 1.48f, 0, .105f, 1.72f, 3.1f);
                    for (int j = -3; j <= 3; j++)
                        Box(Steel, k * 3.438f, 1.46f, j * .4f, .087f, 1.43f, .21f);
                    Box(Ink, k * 1.55f, 1.96f, 2.18f, 2.65f, 2.48f, .105f);
                    for (int j = 0; j < 6; ++j)
                        Box(Edge, k * 1.55f, 1.03f + j * .37f, 2.239f, 2.44f, .21f, .081f);
                    FoundryFan(k * 1.51f);
                }

                // Two insulated mains, one hot feed and one smaller return. Their centre
                // lines turn down into separate flanged sockets on the blower roof.
                Set(Vector3.zero, sign > 0 ? 0 : 180);
                for (int k = -1; k <= 1; k += 2)
                {
                    float z = k * .91f, r = k < 0 ? .56f : .40f;
                    float y = k < 0 ? 6.38f : 5.68f;
                    float end = k < 0 ? 17.15f : 18.39f;
                    FoundryPipe(k < 0 ? Rust : Steel, r, Vector3.forward,
                        V(1.92f, 7.93f, z), V(4.23f, 7.93f, z), V(5.61f, y, z),
                        V(end - 1.08f, y, z), V(end, y - 1.08f, z), V(end, 4.02f, z));
                    FoundryDrum(Ink, V(end, 3.9f, z), .21f, r + .29f, r + .29f, cap: true);
                    FoundryDrum(Orange, V(end, 4.11f, z), .27f, r + .13f, r + .13f, cap: true);
                    for (int j = 0; j < 5; j++)
                    {
                        float x = 6.28f + j * 2.27f;
                        Box(j == 2 ? Gold : Hull, x, y, z, .23f, 2 * r + .14f, 2 * r + .14f, .07f);
                    }
                }
                Box(Ink, 15.6f, 7.45f, 0, .23f, 1.86f, .22f);
                Box(Hull, 15.6f, 6.96f, -.47f, .32f, .19f, 1.65f);
                Box(Hull, 15.6f, 6.44f, .54f, .32f, .2f, 1.58f);
                Box(Ink, 15.6f, 6.17f, .93f, .18f, .36f, .21f);
            }

            void FoundryFan(float x)
            {
                Vector3 save = origin;
                Quaternion rot = frame;
                origin = P(x, 1.93f, -2.12f);
                frame *= Quaternion.Euler(-90, 0, 0);
                Ring(Rust, 0, 1.23f, .18f, .13f, 20);
                Ring(Edge, .01f, 1.07f, .07f, .15f, 20);
                // Each twisted vane is a rigid surface. The stator and its hub stay fixed.
                var fan = new Batch();
                for (int j=0;j<9;j++)
                {
                    float a = j * (2 * Mathf.PI / 9);
                    Vector3 a0=Rad(a)*.209f+Up*.028f, a1=Rad(a+.58f)*.209f+Up*.083f;
                    Vector3 b0=Rad(a+.27f)*.61f+Up*.023f, b1=Rad(a+.79f)*.61f+Up*.095f;
                    Vector3 c0=Rad(a+.46f)*.966f+Up*.036f, c1=Rad(a+.85f)*.956f+Up*.107f;
                    fan.Face(Edge,a0,a1,b1,b0,false);
                    fan.Face(Steel,b0,b1,c1,c0,false);
                    fan.Face(Gold,c0,c1,c1*1.035f,c0*1.035f,false);
                }
                Rotor(fan,"Blast fan",origin,frame,x>0?15:-14,0);
                for (int j=0;j<8;j++)
                {
                    var socket=Rad(j*Mathf.PI/4)*1.151f;
                    Strut(Pale,socket+Up*.115f,socket+Up*.168f,.045f,.04f,6);
                }
                FoundryDrum(Gold, Up * .01f, .134f, .29f, .23f, 12, true);
                origin = save;
                frame = rot;
            }

            void FoundryPress(Vector3 pos, int yaw, bool bearing)
            {
                Set(pos, yaw);
                Solid(0, 1.74f, 0, 3.9f, 3.48f, 3.6f);
                Box(Ink, 0, .29f, 0, 3.9f, .58f, 3.6f, bevel: .185f, lip: .06f);
                Box(Steel, 0, 1.74f, 0, 3.69f, 2.32f, 3.40f, bevel: .13f, lip: .045f);
                Box(Rust, 0, 3.19f, 0, 3.9f, .58f, 3.6f, bevel: .18f, lip: .055f, underside: true);
                for (int i = 0; i < 2; ++i)
                {
                    Set(pos, yaw + 180 * i);
                    Box(Ink, 0, 1.72f, -1.715f, 2.79f, 2.24f, .099f);
                    Box(Hull, 0, 1.69f, -1.77f, 1.89f, 1.72f, .08f);
                    Panel("PRESS", Gold, Ink, 0, 3.17f, -1.843f, 2.02f, .41f, .094f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Orange, k * 1.57f, 1.74f, -1.68f, .42f, 2.36f, .26f, .035f);
                        Box(Edge, k * 1.12f, 1.68f, -1.788f, .19f, 1.98f, .14f);
                        Box(Steel, 0, 1.67f + k * .48f, -1.82f, 1.79f, .48f, .12f);
                        Box(Gold, 0, 1.67f + k * .18f, -1.84f, 1.64f, .12f, .098f);
                    }
                    Box(Lamp, 0, 1.67f, -1.822f, 1.43f, .067f, .043f);
                    Box(Ink, 1.843f, 1.75f, 0, .1f, 1.85f, 2.65f);
                    for (int j = -2; j <= 2; j++)
                        Box(Edge, 1.912f, 1.74f, j * .49f, .116f, 1.66f, .29f);
                }
                Set(pos);
                if (!bearing)
                {
                    Box(Hull, 0, 3.66f, 0, 2.74f, .36f, 3.03f, bevel: .16f, lip: .065f);
                    Solid(0, 3.66f, 0, 2.74f, .36f, 3.03f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Steel, k * .74f, 3.92f, 0, .81f, .16f, 2.56f);
                        Solid(k * .74f, 3.92f, 0, .81f, .16f, 2.56f);
                    }
                    return;
                }

                Solid(0, 6.84f, 0, 1.12f, 6.72f, 1.12f);
                Box(Hull, 0, 6.96f, 0, 1.12f, 6.48f, 1.12f, bevel: .15f, lip: .05f);
                Box(Edge, 0, 3.69f, 0, 1.79f, .42f, 1.79f, bevel: .19f, lip: .075f);
                Box(Rust, 0, 10.36f, 0, 1.48f, .32f, 1.48f, bevel: .165f, lip: .06f, underside: true);
                Box(Gold, 0, 10.6f, 0, .74f, .16f, .74f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Orange, k * .555f, 5.87f, 0, .13f, 3.99f, .55f);
                    Box(Steel, 0, 5.87f, k * .56f, .64f, 3.99f, .12f);
                    Box(Gold, 0, 5.87f, k * .624f, .24f, 3.82f, .069f);
                }
                Beam(Hull, V(0, 5.61f, 0), V(-Mathf.Sign(pos.x) * 3.08f, 7.79f, 0), .35f, .37f);
                Beam(Hull, V(0, 6.14f, 0), V(0, 8.35f, -Mathf.Sign(pos.z) * 3.08f), .35f, .37f);
            }

            void FoundryRack(Vector3 pos, int yaw, float width, bool tall)
            {
                Set(pos, yaw);
                int layers = tall ? 5 : 2;
                float height = .26f + layers * .36f;
                Solid(0, height * .5f, 0, width, height, 1.56f);
                Box(Hull, 0, .13f, 0, width, .26f, 1.56f, .09f, lip:.036f);
                // Recessed fork pockets and steel shoes.
                for (int s=-1;s<=1;s+=2)
                {
                    Box(Ink,s*width*.214f,.12f,0,.62f,.16f,1.576f,.032f);
                    Box(Steel,s*width*.214f,.042f,0,.68f,.052f,1.603f,.019f);
                }
                for (int j = 0; j < layers; j++)
                {
                    float y = .26f + j * .36f;
                    Box(Ink, 0, y + .032f, 0, width - .28f, .064f, 1.38f);
                    Box((j & 1) == 0 ? Steel : Edge, 0, y + .212f, 0, width - .03f, .296f, 1.49f, .059f,lip:.037f,underside:true);
                    for (int k = -1; k <= 1; k += 2)
                        Box(j == layers - 1 ? Gold : Rust, k * (width * .5f - .015f),
                            y + .212f, 0, .068f, .23f, 1.31f,.026f,lip:.018f,underside:true);
                }
                for (int k = -1; k <= 1; k += 2)
                {
                    float x = k * (width * .5f - .54f);
                    Box(Orange, x, (height + .23f) * .5f, 0, .22f, height - .19f, 1.555f);
                    Box(Ink, x, height - .174f, 0, .304f, .244f, 1.608f,.043f,lip:.032f);
                    for (int s=-1;s<=1;s+=2)
                    {
                        Strut(Edge,V(x,height-.174f,s*.798f),V(x,height-.174f,s*.842f),.093f,.084f,8);
                        Strut(Ink,V(x,height-.174f,s*.84f),V(x,height-.174f,s*.851f),.045f,.041f,6);
                        Box(Pale,x,.451f,s*.778f,.23f,.071f,.036f);
                    }
                    for(int s=-1;s<=1;s+=2)
                        Box(Gold,s*width*.5f,height-.136f,.468f*k,.063f,.123f,.109f,.022f);
                }
            }
        }
    }
}
