using UnityEngine;

namespace Skybreak
{
    public static partial class Arena
    {
        sealed partial class Station
        {
            // HARBOR 24. The shared builder owns the apron, the sign atlas and TransformPoint.
            // Menu: (-17.4, 11.4, -19.2) looking at (-4.1, 4.95, 1.1), vertical FOV 49.
            Vector3[] Harbor()
            {
                HarborGantry();
                Finish("24 / Quayside crane");
                HarborLift();
                Finish("24 / Spreader and load");

                for (int s = 1; s >= -1; s -= 2)
                {
                    int yaw = s == 1 ? 0 : 180;
                    HarborPier(s, yaw);
                    Finish(s == 1 ? "24 / East transfer" : "24 / West transfer");

                    // Two-high stacks back the ramp. Single bays turn the corner into mid.
                    HarborBox(V(8.5f * s, 0, -13.8f * s), yaw, s == 1 ? Hull : Teal);
                    HarborBox(V(8.5f * s, 2.6f, -13.8f * s), yaw, White, true);
                    HarborBox(V(-8.45f * s, 0, -11.85f * s), yaw, White);
                    HarborBox(V(-8.45f * s, 2.6f, -11.85f * s), yaw, s == 1 ? Teal : Hull, true);
                    HarborBox(V(-4.55f * s, 0, -7.5f * s), yaw, s == 1 ? Hull : Teal, true);
                    HarborBox(V(2.45f * s, 0, -14.2f * s), yaw + 90, s == 1 ? Teal : Hull);
                    HarborBox(V(20.35f * s, 0, -6.7f * s), yaw + 90, s == 1 ? Hull : White, true);
                    HarborCooler(s, yaw);
                    Set(V(2.45f * s, 1.64f, -19.75f * s), yaw + 180);
                    Solid(0, 1.29f, 0, 18, 2.58f, .42f);
                    Box(Hull, 0, 1.16f, 0, 18, 2.32f, .42f, bevel: .12f);
                    Box(White, 0, 2.45f, 0, 18.05f, .26f, .46f, bevel: .12f, lip: .05f);
                    for (int j = -1; j <= 1; ++j)
                    {
                        Box(Teal, 6 * j, 1.22f, -.21f, 5.61f, 1.86f, .092f);
                        Box(Glass, 6 * j, 1.45f, -.26f, 5.3f, .98f, .07f);
                    }
                    HarborLocker(V(-7.65f * s, 0, -16.32f * s), yaw + 90, 2.7f, 3.24f, 1.9f);
                    HarborLocker(V(20.2f * s, 0, 5.4f * s), yaw, 3.25f, 2.02f, 2.05f);
                    HarborLocker(V(4.05f * s, 0, -4.15f * s), yaw, 2.9f, .92f, 1.65f);
                    Finish(s == 1 ? "24 / South stacks" : "24 / North stacks");
                }

                return new[] {
                    V(-5.25f, 0, 16.55f), V(4.4f, 0, 16.1f), V(12, 0, 17.5f),
                    V(20.35f, 0, 10.3f), V(-19.85f, 0, -.6f),
                    V(5.45f, 0, -16.60f), V(-1.75f, 0, -18.32f), V(-11.2f, 0, -16.65f),
                    V(-20.35f, 0, -10.3f), V(20.25f, 0, -2.3f)
                };
            }

            // Dimension both the render beam and the ray hull in the same inclined frame.
            void HarborStrut(int paint, Vector3 a, Vector3 b, float width, float depth)
            {
                var pitch = Quaternion.FromToRotation(Up, b - a);
                // Only the main gantry legs need a chamfer. Keep the ropes and stays square.
                if (width >= 1f)
                {
                    Vector3 mid = (a + b) * .5f;
                    Box(paint, mid.x, mid.y, mid.z, width, (b - a).magnitude, depth, bevel: .16f, tilt: pitch);
                }
                else Beam(paint, a, b, width, depth);
                HullBox(origin + frame * ((a + b) * .5f), V(width, (b - a).magnitude, depth),
                        frame * pitch);
            }

            void HarborGantry()
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    // Split bogies leave a real east-west passage beneath each A-frame.
                    Set(V(s * 8.9f, 0, 0));
                    for (int k = -1; k <= 1; k += 2)
                    {
                        float z = 3.25f * k;
                        Solid(0, 1.54f, z, 2.04f, 3.08f, 2.4f);
                        Box(Ink, 0, .29f, z, 2.04f, .58f, 2.4f, bevel: .14f, lip: .035f);
                        Box(Teal, 0, 1.65f, z, 1.96f, 2.14f, 2.32f, bevel: .16f);
                        Box(White, 0, 2.9f, z, 2.06f, .36f, 2.42f, bevel: .17f, lip: .07f);
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Box(Hull, side * .987f, 1.65f, z, .09f, 1.71f, 1.34f);
                            Box(Mint, side * 1.045f, 2.22f, z, .04f, .108f, 1.03f);
                            Box(Gold, side * .71f, .36f, z, .33f, .24f, 2.46f);
                        }
                        Box(Hull, 0, 1.68f, z + k * 1.16f, 1.13f, 1.42f, .09f);
                        for (int i = 0; i < 3; ++i)
                            Box(Edge, 0, 1.28f + i * .33f, z + k * 1.22f, .83f, .14f, .08f);
                        var foot = V(0, 2.86f, z);
                        var knee = V(0, 9.97f, 1.38f * k);
                        HarborStrut(Teal, foot, knee, 1.48f, 1.48f);
                        var sill = V(s * .735f, 0, 0);
                        Beam(Hull, Vector3.Lerp(foot, knee, .08f) + sill,
                             Vector3.Lerp(foot, knee, .91f) + sill, .13f, .85f);
                        Beam(White, Vector3.Lerp(foot, knee, .23f),
                             Vector3.Lerp(foot, knee, .32f), 1.56f, 1.57f);
                        HarborStrut(Teal, V(0, 6.78f, 2.18f * k),
                                    V(-s * 2.97f, 10.04f, 1.46f * k), .63f, .78f);
                    }
                    Solid(0, 9.77f, 0, 2.2f, .64f, 4.95f);
                    Box(Hull, 0, 9.77f, 0, 2.2f, .64f, 4.95f, bevel: .19f, lip: .07f, underside: true);
                    Box(White, 0, 9.78f, 0, 2.26f, .23f, 4.98f, .11f);
                    Solid(0, 7.1f, 0, 1.2f, .65f, 4.12f);
                    Box(Teal, 0, 7.1f, 0, 1.2f, .65f, 4.12f, bevel: .13f, lip: .055f, underside: true);
                    Box(Lamp, 0, 6.75f, 0, .42f, .068f, 2.4f);

                    Set(Vector3.zero, s == 1 ? 0 : 180);
                    // Twin bridge girders with a clear slot for the hoist ropes.
                    Solid(0, 10.96f, -1.73f, 24.6f, 1.74f, 1.04f);
                    Box(Teal, 0, 10.94f, -1.73f, 24.6f, 1.38f, .92f, bevel: .14f);
                    Box(Hull, 0, 10.17f, -1.73f, 24.64f, .16f, 1.05f, bevel: .11f, lip: .04f, underside: true);
                    Box(White, 0, 11.73f, -1.73f, 24.64f, .2f, 1.05f, bevel: .13f, lip: .055f);
                    Box(Steel, 0, 11.91f, -1.73f, 24.03f, .16f, .3f);
                    for (int end = -1; end <= 1; end += 2)
                    {
                        Box(White, end * 11.62f, 10.94f, -1.73f, .94f, 1.4f, .99f);
                        Box(Gold, end * 10.84f, 10.94f, -1.73f, .26f, 1.4f, .98f);
                        Box(Hull, end * 7.81f, 10.94f, -2.2f, 3.67f, .64f, .11f);
                        Box(Mint, end * 7.81f, 10.94f, -2.268f, 3.15f, .115f, .048f);
                        Box(Lamp, end * 4.54f, 10.05f, -1.73f, 1.76f, .096f, .39f);
                    }
                    Panel("HARBOR", Ink, White, -1.05f, 10.94f, -2.295f, 5.42f, 1.15f, .121f, 6);
                    HarborNumber();

                    Solid(11.74f, 10.96f, 0, 1.04f, 1.6f, 2.54f);
                    Box(Hull, 11.74f, 10.96f, 0, 1.04f, 1.6f, 2.54f);
                    Box(Teal, 11.74f, 11.89f, 0, 1.05f, .26f, 2.39f, bevel: .11f, lip: .045f);
                    Box(Ink, 11.74f, 12.14f, 0, .58f, .24f, .58f, .09f);
                    Box(Red, 11.74f, 12.42f, 0, .32f, .32f, .32f, .08f);
                    // Service rails on the ends of the bridge, clear of the trolley.
                    for (int i = 0; i < 4; i++)
                        Box(Hull, 5.62f + 1.74f * i, 12.25f, -2.04f, .12f, .84f, .12f);
                    Box(Gold, 8.23f, 12.74f, -2.04f, 5.36f, .14f, .15f);
                }

                // Offset glazed operator pod, docked against the starboard leg.
                Set(V(6.38f, 0, -2.94f));
                Solid(0, 8.68f, 0, 2.39f, 2.82f, 2.3f);
                Box(Hull, 0, 9.83f, .3f, 2.13f, .52f, 2.61f, .13f);
                Box(White, 0, 9.405f, 0, 2.55f, .33f, 2.44f, bevel: .21f, lip: .075f, underside: true);
                Box(Ink, 0, 8.52f, 0, 2.32f, 1.44f, 2.18f, .2f);
                Box(Glass, 0, 8.55f, 0, 2.37f, 1.24f, 2.23f, .23f);
                Box(Trim, 0, 8.94f, 0, 2.39f, .13f, 2.25f, .23f);
                Box(White, 0, 7.535f, 0, 2.34f, .53f, 2.18f, bevel: .2f, lip: .055f, underside: true);
                Box(Gold, 0, 7.62f, -1.096f, 1.78f, .17f, .07f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Hull, k * .83f, 8.52f, -1.115f, .11f, 1.45f, .132f);
                    Box(Hull, k * 1.168f, 8.52f, .38f, .12f, 1.45f, .13f);
                }
            }

            // Raised stencilled 24. The shared apron font has no digit 4.
            void HarborNumber()
            {
                Box(Gold, 2.78f, 10.94f, -2.235f, 1.94f, 1.15f, .12f);
                for (int i = -1; i <= 1; ++i)
                    Box(Ink, 2.38f, 10.94f + .34f * i, -2.319f, .58f, .14f, .064f);
                Box(Ink, 2.6f, 11.11f, -2.319f, .14f, .2f, .064f);
                Box(Ink, 2.16f, 10.77f, -2.319f, .14f, .2f, .064f);
                Box(Ink, 3.38f, 10.94f, -2.319f, .14f, .82f, .064f);
                Box(Ink, 3.085f, 10.85f, -2.319f, .45f, .14f, .064f);
                Box(Ink, 2.93f, 11.135f, -2.319f, .14f, .43f, .064f);
            }

            void HarborLift()
            {
                const float x = 1.15f;
                Set(V(x, 0, 0));
                Solid(0, 12.33f, 0, 5.2f, .68f, 4.32f);
                Box(Ink, 0, 12.18f, 0, 5.18f, .38f, 4.29f, bevel: .17f, lip: .055f, underside: true);
                Box(Teal, 0, 12.52f, 0, 5.27f, .3f, 4.38f, bevel: .16f, lip: .065f);
                Solid(-.22f, 13.14f, 0, 3.93f, .94f, 2.75f);
                Box(White, -.22f, 13.14f, 0, 3.93f, .94f, 2.75f, bevel: .22f, lip: .08f);
                Box(Teal, -.72f, 13.14f, 0, 2.18f, .72f, 2.81f);
                Box(Steel, 1.02f, 13.14f, 0, .81f, .51f, 2.84f);
                for (int j = -1; j <= 1; ++j)
                    Box(Hull, -.72f + .5f * j, 13.14f, 0, .23f, .42f, 2.87f);
                Solid(0, 7.26f, 0, 6.07f, .52f, 2.43f);
                Box(Hull, 0, 7.09f, 0, 6.05f, .18f, 2.41f);
                Box(Gold, 0, 7.35f, 0, 6.12f, .34f, 2.45f, bevel: .14f, lip: .06f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Ink, k * 2.37f, 7.65f, 0, .62f, .26f, 2.24f, .07f);
                    Solid(k * 2.37f, 7.65f, 0, .62f, .26f, 2.24f);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        HarborStrut(Ink, V(k * 2.37f, 7.74f, .91f * side),
                                    V(k * 1.49f, 12.04f, .91f * side), .121f, .121f);
                        Box(Orange, k * 2.82f, 7.08f, side * 1.21f, .33f, .55f, .24f);
                    }
                }
                // Paired sheaves and recessed hubs on the lifting beam. Each cable
                // meets its groove and continues upward into a matching trolley fairlead.
                for (int s=-1;s<=1;s+=2)
                {
                    Set(V(x,0,0),s>0?0:180);
                    for (int k=-1;k<=1;k+=2)
                    {
                        float xx=k*2.37f;
                        Strut(Ink,V(xx,7.70f,-.73f),V(xx,7.70f,-1.115f),.418f,.418f,16);
                        Strut(Gold,V(xx,7.70f,-1.10f),V(xx,7.70f,-1.19f),.373f,.358f,16);
                        Strut(Hull,V(xx,7.70f,-1.18f),V(xx,7.70f,-1.215f),.292f,.278f,16);
                        Strut(Pale,V(xx,7.70f,-1.21f),V(xx,7.70f,-1.257f),.104f,.097f,8);
                        Strut(Steel,V(xx+k*.325f,7.74f,-.91f),V(k*1.815f,12.04f,-.91f),.041f,.041f,6,false);
                        Box(Gold,k*1.654f,12.02f,-.91f,.66f,.29f,.58f,.061f,lip:.05f);
                        for (int n=0;n<4;n++)
                            Box(Ink,k*(.96f+.32f*n),7.355f,-1.228f,.16f,.281f,.023f,
                                tilt:Quaternion.Euler(0,0,-24*k));
                    }
                    Box(Ink,0,7.33f,-1.221f,1.52f,.246f,.058f,.021f);
                    Box(Lamp,0,7.336f,-1.257f,1.24f,.091f,.043f);
                }
                HarborBox(V(x, 4.4f, 0), 0, Orange, true);
                Set(V(x, 4.4f, 0));
                for (int i = -1; i <= 1; ++i)
                    Box(Steel, 1.8f * i, -.016f, 0, .29f, .062f, 2.33f);
            }

            // Use one collision volume per freight box. Fold the side sheet itself
            // to form ribs, keeping its silhouette and the lock bars inside the corner posts.
            void HarborBox(Vector3 pos, int yaw, int paint, bool marked = false)
            {
                Set(pos, yaw);
                Solid(0, 1.3f, 0, 6.2f, 2.6f, 2.6f);
                Box(Ink, 0, .095f, 0, 6.2f, .19f, 2.6f, .063f);
                Box(Steel, 0, 2.505f, 0, 6.2f, .19f, 2.6f, .063f, openTop: true);
                for (int i = 0; i < 8; ++i) rim[i].y = pos.y + 2.6f;
                casework.Cap(rim, Skin(0), .063f / 6.2f, .063f / 2.6f);
                for (int side = 0; side < 2; ++side)
                {
                    Set(pos, yaw + 180 * side);
                    Vector3 prev = V(-2.88f, .19f, -1.209f);
                    for (int i = 0; i < 9; ++i)
                    {
                        float l = -2.88f + i * .64f;
                        HarborFold(ref prev, paint, l + .11f, -1.27f);
                        HarborFold(ref prev, paint, l + .36f, -1.27f);
                        HarborFold(ref prev, paint, l + .47f, -1.209f);
                        HarborFold(ref prev, paint, l + .64f, -1.209f);
                    }
                    Box(paint, 2.928f, 1.3f, 0, .177f, 2.22f, 2.072f);
                    LockBars(3.017f,2.6f,White);
                    for (int s=-1;s<=1;s+=2)
                    {
                        float y=1.30f+s*1.205f;
                        for (int k=-1;k<=1;k+=2)
                        {
                            Box(Edge,k*2.94f,y,-1.24f,.308f,.182f,.147f,.038f);
                            Box(Ink,k*2.94f,y,-1.311f,.157f,.082f,.021f,.009f);
                        }
                    }
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(Hull, k * 2.977f, 1.3f, -1.168f, .246f, 2.22f, .264f, .035f);
                        Box(Gold, k * 2.977f, 2.195f, -1.294f, .197f, .215f, .042f);
                    }
                    if (marked)
                    {
                        bool lifting = paint == Orange;
                        string mark = lifting ? "AIR" : pos.y > 0 ? (paint == White ? "COLD" : "B-01") :
                                      Mathf.Abs(pos.x) > 18 ? "PORT" : "D-02";
                        Panel(mark, Ink, White, -.54f, 1.38f, -1.326f,
                              2.54f, .92f, .123f, 6);
                        Box(lifting ? White : Gold, 1.12f, 1.38f, -1.264f, .42f, .92f, .123f);
                    }
                    else
                    {
                        Box(White, -2.23f, 1.74f, -1.258f, .71f, .61f, .12f);
                        Box(Teal, -2.23f, 1.89f, -1.327f, .56f, .105f, .05f);
                    }
                }
            }

            void HarborFold(ref Vector3 prev, int paint, float x, float z)
            {
                Vector3 next = V(x, .19f, z);
                Quad(paint, prev, prev + Up * 2.22f, next + Up * 2.22f, next);
                prev = next;
            }

            // Walk up from the inside, turn on the pier, then descend along the outside lane.
            // A 2.44 m clear underpass crosses the raised lane between its two abutments.
            void HarborPier(int s, int yaw)
            {
                int paint = s == 1 ? Teal : Hull;
                Set(V(15.2f * s, 0, 0), yaw);
                Solid(0, 1.22f, -8.45f, 4, 2.44f, 3.9f);
                Solid(0, 1.22f, 1.55f, 4, 2.44f, 2.1f);
                Box(Hull, 0, 1.22f, -8.45f, 4, 2.44f, 3.9f, bevel: .1f);
                Box(Hull, 0, 1.22f, 1.55f, 4, 2.44f, 2.1f, bevel: .105f);
                Solid(0, 2.62f, -3.9f, 4, .36f, 13);
                Box(Steel, 0, 2.54f, -3.9f, 4, .2f, 13);
                Box(Pale, 0, 2.72f, -3.9f, 4, .16f, 13, openTop: true);
                for (int side = -1; side <= 1; side += 2)
                {
                    Box(paint, side * 1.995f, 1.25f, 1.55f, .079f, 1.99f, 1.78f);
                    Box(White, side * 1.99f, 1.22f, -6.81f, .082f, 2.35f, .48f);
                    Box(White, side * 2.034f, 1.22f, .84f, .042f, 2.35f, .4f);
                    Box(Mint, side * 2.026f, 2.54f, -3, .081f, .093f, 5.57f);
                    Box(Lamp, side * 1.32f, 2.421f, -3, .17f, .052f, 3.81f);
                }
                Box(paint, 1.998f, 1.23f, -8.63f, .085f, 2.03f, 2.83f);
                Box(White, 0, 1.3f, -10.398f, 3.6f, 1.88f, .09f);
                Panel(s == 1 ? "PIER A" : "PIER B", Ink, White, 0, 1.3f, -10.541f,
                      3.19f, .99f, .114f, 5);
                // Painted edges close the top face without any secondary surface.
                HarborStripe(-2, -1.84f, Hull);
                HarborStripe(-1.84f, -1.6f, Gold);
                HarborStripe(-1.6f, 1.6f, Deck);
                HarborStripe(1.6f, 1.84f, Gold);
                HarborStripe(1.84f, 2, Hull);
                HarborLocker(V(13.58f * s, 2.8f, -1.62f * s), yaw + 90, 3.41f, .9f, .75f);
                HarborLocker(V(16.24f * s, 2.8f, -4.33f * s), yaw + 90, 2.5f, 2.39f, 1.82f);
                HarborRamp(V(4.6f * s, 0, -8.6f * s), yaw + 90, 3.6f);
                HarborRamp(V(15.2f * s, 0, 11.2f * s), yaw + 180, 4);

                // Wind fence occupies the existing wall cap. Its top clears a running
                // jump from the raised firing lip and from the outer freight stack.
                Set(V(23.75f * s, 1.64f, 0), yaw + 90);
                Solid(0, 1.55f, 0, 30, 3.1f, .4f);
                // Continue the fence past the outer stack so a diagonal sprint jump
                // cannot cut around its end onto the original parapet.
                Solid(16.93f, 1.2f, 0, 3.86f, 2.4f, .4f);
                Box(Hull, 16.93f, 1.1f, 0, 3.86f, 2.2f, .4f, bevel: .09f);
                Box(White, 16.93f, 2.3f, 0, 3.86f, .2f, .46f, bevel: .095f, lip: .04f);
                Box(paint, 17, 1.18f, -.2f, 3.44f, 1.67f, .073f);
                Box(Hull, 0, .27f, 0, 30, .54f, .4f);
                Box(White, 0, 2.975f, 0, 30, .25f, .46f, bevel: .11f, lip: .05f);
                for (int i = -2; i <= 2; ++i)
                {
                    float x = 6 * i;
                    Box(Glass, x, 1.695f, 0, 6, 2.31f, .21f);
                    Box(Trim, x, 2.5f, -.108f, 5.91f, .16f, .083f);
                    Box(paint, x, .52f, -.21f, 5.81f, .29f, .09f);
                }
                for (int i = -3; i <= 2; ++i)
                    Box(White, i * 6 + 3, 1.693f, 0, .22f, 2.34f, .42f);
            }

            void HarborStripe(float a, float b, int paint)
            {
                Quad(paint, V(a, 2.8f, -10.4f), V(a, 2.8f, 2.6f),
                     V(b, 2.8f, 2.6f), V(b, 2.8f, -10.4f));
            }

            // The local +Z axis runs from toe to landing. The lower end of the tilted
            // box is buried below the apron, its other end is inside the abutment.
            void HarborRamp(Vector3 toe, int yaw, float width)
            {
                Set(toe, yaw);
                const float run = 8.6f, rise = 2.8f;
                float r = width * .5f;
                var top = V(0, rise, run);
                var slope = Quaternion.Euler(-Mathf.Atan2(rise, run) * Mathf.Rad2Deg, 0, 0);
                float thick = rise * top.magnitude / run;
                HullBox(origin + frame * ((top - slope * Up * thick) * .5f),
                        V(width, thick, top.magnitude), frame * slope);
                Vector3 size = frame * V(width, 0, run);
                Vector3 mid = P(0, 0, run * .5f);
                Contact(mid.x, mid.z, Mathf.Abs(size.x), Mathf.Abs(size.z));
                for (int k = -1; k <= 1; k += 2)
                {
                    float x = k*r;
                    Vector3 a = P(x, 0, 0), b = P(x, rise, run), c = P(x, 0, run);
                    if (k > 0) Surface(Hull).Face(Hull, a, b, c, a, true);
                    else Surface(Hull).Face(Hull, c, b, a, c, true);
                    HarborLane(x, x - k*.16f, top, Hull);
                    HarborLane(x - k*.16f, x - k*.4f, top, Gold);
                }
                HarborLane(.4f-r, r-.4f, top, Edge);
            }

            void HarborLane(float a, float b, Vector3 top, int paint)
            {
                if (a > b) (a, b) = (b, a);
                Vector3 left = V(a, 0, 0), right = V(b, 0, 0);
                Quad(paint, left, top + left, top + right, right);
            }

            void HarborLocker(Vector3 pos, int yaw, float w, float h, float d)
            {
                Set(pos, yaw);
                Solid(0, h * .5f, 0, w, h, d);
                float shoe = h > 1 ? .27f : .17f;
                float body = h - .14f - shoe, y = shoe + body * .5f;
                Box(Hull, 0, shoe * .5f, 0, w, shoe, d, bevel: .1f);
                Box(h > 2.5f ? Pale : White, 0, y, 0, w - .08f, body, d - .08f, bevel: .11f);
                Box(Steel, 0, h - .07f, 0, w, .14f, d, bevel: .11f, lip: .035f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Teal, k * (w * .5f - .33f), y, 0, .29f, body - .06f, d + .017f);
                    Box(Hull, 0, y, k * (d * .5f - .02f), w * .43f, .31f, .085f);
                    Box(Gold, 0, y, k * (d * .5f + .029f), w * .34f, .11f, .044f);
                    Box(Teal, k * (w * .5f - .032f), y, 0, .095f, body * .71f, d * .59f);
                }
            }

            void HarborCooler(int s, int yaw)
            {
                Set(V(15.6f * s, 0, 14.66f * s), yaw);
                Solid(0, 1.31f, 0, 2.4f, 2.62f, 3.43f);
                Box(Hull, 0, .16f, 0, 2.4f, .32f, 3.43f, bevel: .13f, lip: .035f);
                Box(White, 0, 1.36f, 0, 2.32f, 2.08f, 3.31f, bevel: .16f);
                Box(Teal, 0, 2.51f, 0, 2.4f, .22f, 3.43f, bevel: .15f, lip: .06f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Hull, k * 1.16f, 1.33f, 0, .08f, 1.42f, 2.66f);
                    for (int j = -1; j <= 1; j++)
                        Box(Steel, k * 1.199f, 1.33f + j * .36f, 0, .067f, .19f, 2.32f);
                    Box(Teal, k * .62f, 1.36f, 0, .34f, 2, 3.39f);
                }
            }
        }
    }
}
