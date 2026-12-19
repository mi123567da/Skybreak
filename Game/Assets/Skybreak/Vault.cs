using UnityEngine;

namespace Skybreak
{
    public static partial class Arena
    {
        sealed partial class Station
        {
            // VAULT 05. Menu eye (6, 5.6, -9.4), target (-4.3, 5.15, 7.15), vertical FOV 58.
            Vector3[] Vault()
            {
                VaultRoof();
                VaultEnds();
                Finish("Vault / bulkheads");

                VaultDoor();
                Finish("Vault / time lock");

                for (int s = -1; s <= 1; s += 2)
                {
                    VaultWing(s);
                    Finish(s > 0 ? "Vault / east" : "Vault / west");
                }

                for (int s = -1; s <= 1; s += 2)
                {
                    // Two different approaches to the light well. The low end is jumpable.
                    for (int k = -1; k <= 1; k += 2)
                    {
                        VaultSafe(V(5.48f * k, 0, s * 10.65f), k > 0 ? 0 : 180, 3.9f, 2.46f, 2.05f);
                        VaultSafe(V(2.34f * k, 0, s * 10.65f), k > 0 ? 0 : 180, 2.38f, .94f, 1.8f);
                    }
                    VaultSafe(V(3.65f * s, 0, 2.38f * s), 90, 4.52f, 2.78f, 2.36f);
                    VaultSafe(V(3.65f * s, 0, -1.28f * s), 90, 2.8f, .94f, 2.16f);
                    VaultSafe(V(7.64f * s, 0, -6.43f * s), 0, 3.6f, 2.3f, 1.65f);
                }
                Finish("Vault / strongboxes");

                // Feet in arena space. Generate owns the single conversion to world coordinates.
                return new[] {
                    V(-18.9f, 0, 15.1f), V(11.5f, 0, 4.2f), V(5.95f, 0, 13.52f),
                    V(18.9f, 0, 15.1f), V(20f, 0, .52f), V(18.9f, 0, -15.1f),
                    V(0, 0, -14.25f), V(-11.5f, 0, -4.2f), V(-18.9f, 0, -15.1f),
                    V(-20f, 0, -.52f)
                };
            }

            void VaultRoof()
            {
                // The world sun comes from (-.62, .68, -.39). The west ribbon at 18-42
                // degrees projects across the centre aisle. Frosted panes admit the sun
                // without revealing the outdoor scenery. Only their mesh skips shadows.
                const float radius = 11.2f, spring = 5.3f, run = 35.48f;
                Quaternion arch = Quaternion.Euler(-90, 0, 0);
                Set(V(0, spring, 0));
                frame = arch;
                for (int i = 0; i < 3; ++i)
                    Ring(White, -run / 2, radius + .28f, .28f, run, 4, 18 + 60 * i, 24);
                batches[0].Flush(root, surfaces[0], "Vault / roof lights", true);
                Ring(Hull, -run / 2, radius + .38f, .38f, run, 3, 0, 18, Steel);
                Ring(Hull, -run / 2, radius + .38f, .38f, run, 6, 42, 36, Cell);
                Ring(Hull, -run / 2, radius + .38f, .38f, run, 6, 102, 36, Cell);
                Ring(Hull, -run / 2, radius + .38f, .38f, run, 3, 162, 18, Steel);

                Set(Vector3.zero);
                for (int i = 0; i < 30; ++i)
                {
                    float a = (3 + 6 * i) * Mathf.Deg2Rad;
                    Vector3 normal = V(Mathf.Cos(a), Mathf.Sin(a), 0);
                    // One long, tangent collision slab per six-degree chord, including glass.
                    HullBox(Up * spring + normal * (radius * Mathf.Cos(3 * Mathf.Deg2Rad) + .14f),
                        V(1.21f, .28f, run), Quaternion.Euler(0, 0, 6 * i - 87));
                }
                for (int i = 0; i < 9; ++i)
                {
                    float angle = 18 + 60 * (i / 3) + 12 * (i % 3);
                    float a = angle * Mathf.Deg2Rad;
                    bool mullion = i % 3 == 1;
                    Box(mullion ? Edge : Ink, 11.16f * Mathf.Cos(a), spring + 11.16f * Mathf.Sin(a),
                        0, mullion ? .13f : .32f, .23f, run, 0, Quaternion.Euler(0, 0, angle - 90));
                }

                // Deep transverse girders, with a recessed web and a warm inner reveal.
                Set(V(0, spring, 0));
                frame = arch;
                for (int i = -2; i <= 2; ++i)
                {
                    float z = i * 8.2f;
                    Ring(Edge, z - .23f, 11.26f, .96f, .46f, 30, 0, 180, Hull);
                    Ring(White, z - .38f, 10.61f, .35f, .76f, 30, 0, 180, Steel);
                    Ring(Ink, z - .15f, 10.32f, .14f, .3f, 30, 0, 180);
                    for (int k = 0; k < 2; ++k)
                    {
                        float start = k == 0 ? 12 : 144;
                        Ring(Gold, z - .165f, 10.21f, .12f, .33f, 4, start, 24);
                        Ring(Lamp, z - .086f, 10.12f, .06f, .172f, 2, start + 6, 12);
                    }
                }
                for (int i = -2; i < 2; ++i)
                {
                    for (int k = 0; k < 3; ++k)
                        Ring(Trim, i * 8.2f + 4, 11.24f, .23f, .2f, 4, 18 + 60 * k, 24);
                    for (int k = 0; k < 2; ++k)
                    {
                        float start = k == 0 ? 7 : 169;
                        Ring(Hull, i * 8.2f + .35f, 11.23f, .22f, 7.5f, 1, start, 4);
                        Ring(Trim, i * 8.2f + .72f, 11.06f, .12f, 6.76f, 1, start + .6f, 2.8f);
                        Ring(Lamp, i * 8.2f + 1.32f, 10.98f, .08f, 5.56f, 1, start + 1.7f, .6f);
                    }
                }
                Set(Vector3.zero);
            }

            void VaultEnds()
            {
                for (int side = 0; side < 2; ++side)
                {
                    Set(Vector3.zero, side * 180);
                    // The new liner stands inside all of the stock apron rails.
                    Solid(0, 8.52f, 18.63f, 47.1f, 17.04f, 1.86f);
                    Box(Cell, 0, 8.52f, 18.58f, 45.2f, 17.04f, 1.76f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        float x = 8.45f * k;
                        Solid(x, 4.68f, 16.62f, 2.08f, 9.36f, 2.2f);
                        Box(Ink, x, 4.68f, 16.65f, 2.08f, 9.36f, 2.14f, bevel: .14f, lip: .07f);
                        Box(Pale, x, 4.87f, 15.57f, 1.78f, 8.46f, .18f, .055f);
                        Box(Hull, x, 4.98f, 15.465f, 1.04f, 6.89f, .08f);
                        for (int i = 0; i < 5; ++i)
                            Box(i == 4 ? Lamp : Gold, x, 2.36f + i * 1.31f, 15.416f, .48f, 1.04f, .046f);
                        Box(Steel, x, .66f, 15.58f, 1.93f, 1.32f, .24f);
                        // A sealed bank of drawers on the end of each side aisle.
                        for (int i = -1; i <= 1; ++i)
                        {
                            float col = k * (17.2f + i * 3.17f);
                            Box(Hull, col, 2.62f, 17.65f, 3.1f, 5.04f, .19f);
                            for (int j = 0; j < 4; ++j)
                            {
                                float y = .94f + j * 1.13f;
                                Box(j == 2 ? Pale : Steel, col, y, 17.544f, 2.91f, 1.03f, .084f);
                                Box(Ink, col, y, 17.495f, .82f, .18f, .062f);
                                Box(j == 2 ? Gold : Trim, col, y, 17.45f, .61f, .081f, .051f);
                            }
                        }
                        Solid(17.2f * k, 2.59f, 17.59f, 9.5f, 5.18f, .36f);
                    }
                }

                // The south lift has a dark observation gallery and a large inlaid "05".
                Solid(0, 5.6f, 16.92f, 15, 11.2f, 1.6f);
                Box(Hull, 0, 5.6f, 16.95f, 15, 11.2f, 1.54f, bevel: .18f, lip: .085f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Steel, 2.44f * k, 2.21f, 16.142f, 4.78f, 4.42f, .14f);
                    Box(White, 5.98f * k, 2.33f, 16.16f, 2.04f, 4.66f, .21f, bevel: .085f, lip: .04f);
                    Box(Gold, .35f * k, 2.22f, 16.052f, .27f, 4.21f, .057f);
                    for (int j = 0; j < 3; ++j)
                        Box(Edge, 2.76f * k, .93f + j * .59f, 16.053f, 3.44f, .16f, .058f);
                }
                Box(Ink, 0, 4.82f, 16, 14.66f, .75f, .7f, bevel: .14f, lip: .04f, underside: true);
                Panel("LIFT", Gold, Ink, 0, 4.83f, 15.597f, 3.71f, .62f, .094f);
                for (int j = -4; j <= 4; ++j)
                {
                    float x = j * 1.56f;
                    Box(Glass, x, 6.25f, 16.12f, 1.47f, 1.81f, .18f);
                    Box(Trim, x, 6.82f, 16.018f, 1.4f, .19f, .049f);
                    Box(Lamp, x, 5.57f, 16.007f, 1.15f, .084f, .077f);
                }
                Box(White, 0, 7.42f, 16, 14.74f, .38f, .61f, bevel: .16f, lip: .075f, underside: true);
                for (int i = 0; i < 2; ++i)
                {
                    float x = (i - .5f) * 2.52f;
                    for (int j = -1; j <= 1; ++j)
                        if (j != 0 || i == 1) Box(Gold, x, 9.28f + j * 1.27f, 16.1f, 2.04f, .34f, .24f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        if (i == 0) Box(Gold, x + k * .85f, 9.28f, 16.1f, .34f, 2.2f, .24f);
                        else Box(Gold, x + k * .85f, 9.28f - k * .635f, 16.1f, .34f, .93f, .24f);
                    }
                }
                Set(Vector3.zero);
            }

            // Diametral strips form the collision polygon of a closed circular drum.
            void VaultDrum(float radius, float front, float back, int strips)
            {
                float half = Mathf.PI / (2 * strips);
                Vector3 size = V(2 * radius * Mathf.Cos(half), 2 * radius * Mathf.Sin(half), back - front);
                for (int i = 0; i < strips; ++i)
                    HullBox(V(0, 7.41f, (front + back) * .5f), size,
                        Quaternion.Euler(0, 0, (i + .5f) * 180 / strips));
            }

            void VaultDoor()
            {
                // The full-width plinth keeps the bottom of the lock behind a solid toe.
                Solid(0, .74f, 16.54f, 14.84f, 1.48f, 2.36f);
                Box(Hull, 0, .63f, 16.57f, 14.84f, 1.26f, 2.3f, bevel: .16f, lip: .045f);
                Box(White, 0, 1.37f, 16.54f, 14.88f, .22f, 2.36f, bevel: .16f, lip: .05f, underside: true);
                Panel("SEALED", Gold, Ink, 0, .72f, 15.32f, 4.1f, .76f, .13f);
                for (int k = -1; k <= 1; k += 2)
                    for (int i = 0; i < 6; ++i)
                        Box(Gold, k * (2.83f + i * .74f), .71f, 15.4f, .34f, .73f, .098f,
                            0, Quaternion.Euler(0, 0, -k * 25));

                VaultDrum(6.84f, 16.49f, 17.77f, 12);
                VaultDrum(5.54f, 16.28f, 16.6f, 8);
                VaultDrum(2.54f, 15.65f, 16.32f, 6);
                Solid(0, 7.41f, 15.61f, 1.28f, 2.22f, .17f);
                Set(V(0, 7.41f, 17.7f));
                Quaternion face = Quaternion.Euler(-90, 0, 0);
                frame = face;
                Ring(Ink, -.12f, 6.85f, 1.74f, 1.16f, 48);
                Ring(Edge, .94f, 6.72f, .21f, .25f, 48);
                Ring(Gold, .99f, 5.77f, .19f, .27f, 48);
                Ring(Steel, .1f, 5.55f, 3.46f, 1.24f, 48);
                Ring(White, 1.29f, 5.45f, .38f, .22f, 48);
                Ring(Ink, 1.321f, 4.87f, .17f, .084f, 48);
                Ring(Hull, 1.32f, 3.42f, .56f, .08f, 48);
                Ring(Edge, 1.38f, 3.26f, .12f, .12f, 48);
                for (int i = 0; i < 12; ++i)
                {
                    float a = 30 * i;
                    Ring(i % 3 == 0 ? Gold : White, 1, 6.46f, .61f, .31f, 4, a - 13, 26);
                    Ring(i % 3 == 0 ? Lamp : Trim, 1.28f, 6.24f, .14f, .07f, 2, a - 6, 12);
                    frame = face * Turn(-a);
                    HullBox(P(4.36f, 1.57f, 0), V(2.86f, .79f, .48f), Quaternion.Euler(0, 0, a));
                    Box(Ink, 4.36f, 1.45f, 0, 2.89f, .29f, .84f, .085f);
                    Box(Pale, 4.48f, 1.63f, 0, 2.12f, .28f, .55f, .09f);
                    Box(Steel, 4.38f, 1.761f, 0, .84f, .065f, .16f);
                    Box(Gold, 5.28f, 1.76f, 0, .35f, .19f, .66f, .052f);
                    Box(Edge, 3.46f, 1.73f, 0, .46f, .32f, .79f, .077f);
                    Box(Ink, 3.46f, 1.898f, 0, .27f, .064f, .31f, .068f);
                    frame = face;
                }
                // A ratcheted central dial, shorter dark notches and a relief key slot.
                Ring(Ink, 1.1f, 2.55f, 2.08f, .67f, 48);
                Ring(Gold, 1.7f, 2.42f, .43f, .27f, 48);
                Ring(White, 1.73f, 1.95f, .21f, .36f, 48);
                Ring(Trim, 1.7f, 1.72f, 1.28f, .4f, 48);
                Ring(Cell, 2.055f, 1.61f, .11f, .12f, 48);
                for (int i = 0; i < 24; ++i)
                {
                    frame = face * Turn(-15 * i);
                    Box(i % 3 == 0 ? Lamp : Hull, 2.205f, 1.977f, 0,
                        i % 3 == 0 ? .32f : .19f, .07f, .105f);
                }
                frame = face;
                // An annular brass escapement turns behind the stationary keyway.
                Ring(Ink,2.099f,1.49f,1.09f,.028f,48);
                Ring(Mint,2.125f,1.04f,.255f,.011f,48);
                var escapement=new Batch();
                Drive(escapement,Gold,1.427f,.49f);
                Rotor(escapement,"Vault / time lock",P(0,2.166f,0),frame,-.89f,0);
                Ring(Ink,2.20f,.864f,.63f,.038f,32);
                Ring(Edge,2.23f,.823f,.54f,.026f,32);
                Ring(Pale,2.25f,.779f,.043f,.017f,32);
                Box(Trim, 0, 2.19f, 0, 1.16f, .149f, 1.16f);
                Box(Ink,0,2.297f,-.45f,.445f,.079f,1.41f,.094f,lip:.034f);
                Box(Ink,0,2.304f,.22f,1.073f,.079f,1.073f,.314f,lip:.027f);
                for(int i=0;i<12;i++)
                {
                    frame=face*Turn(-30*i);
                    Strut(Gold,V(3.46f,1.922f,0),V(3.46f,1.992f,0),.109f,.093f,6);
                    for(int s=-1;s<=1;s+=2)
                        Strut(Edge,V(3.59f,1.595f,.232f*s),V(5.14f,1.595f,.232f*s),.095f,.095f,8);
                    frame=face;
                    Ring(Ink,1.355f,4.66f,.79f,.041f,3,i*30+6,18);
                    Ring(Trim,1.388f,4.58f,.637f,.061f,3,i*30+7,16);
                    Ring(Lamp,1.445f,4.46f,.095f,.022f,2,i*30+9,12);
                }
                Set(Vector3.zero);
            }

            void VaultWing(int side)
            {
                // Looking down a wing, the two cross walls each have a 3.8 m door.
                // Two further openings in the arcade let players leave towards the nave.
                Set(Vector3.zero, side == 1 ? 0 : 180);
                Solid(22.8f, 2.78f, 0, 1.44f, 5.56f, 35.56f);
                Box(Cell, 22.75f, 2.78f, 0, 1.34f, 5.56f, 35.56f);
                Solid(16.8f, 5.56f, 0, 11.31f, .44f, 35.48f);
                Box(Steel, 16.8f, 5.56f, 0, 11.31f, .44f, 35.48f);
                Solid(11.04f, 4.82f, 0, .94f, 1.44f, 35.48f);
                Box(Hull, 11.04f, 4.82f, 0, .94f, 1.44f, 35.48f, bevel: .12f, lip: .05f, underside: true);
                Box(White, 10.54f, 4.39f, 0, .16f, .45f, 35.42f);
                for (int i = -2; i <= 2; ++i)
                {
                    bool end = Mathf.Abs(i) == 2;
                    float z = i * (end ? 7.55f : 8.2f);
                    float d = end ? 5.26f : i == 0 ? 4.08f : 2.72f;
                    Solid(10.78f, 2.69f, z, 2.68f, 5.38f, d);
                    Box(Ink, 10.78f, .33f, z, 2.68f, .66f, d, bevel: .15f, lip: .045f);
                    Box(Pale, 10.78f, 2.66f, z, 2.62f, 4, d - .06f, bevel: .18f, lip: .06f);
                    Box(White, 10.78f, 5.02f, z, 2.68f, .72f, d, bevel: .18f, lip: .06f, underside: true);
                    Box(Cell, 9.49f, 2.57f, z, .15f, 3.8f, d * .68f);
                    Box(Gold, 9.401f, 1.12f, z, .07f, .63f, d * .63f);
                    Box(Trim, 9.4f, 3.49f, z, .092f, 1.84f, .34f);
                    Box(Mint, 9.35f, 3.49f, z, .05f, 1.63f, .13f);
                    Box(Hull, 17.14f, 5.16f, z, 10.56f, .34f, .74f, bevel: .12f, lip: .05f, underside: true);
                    Solid(17.14f, 5.16f, z, 10.56f, .34f, .74f);
                    Box(Lamp, 17.12f, 4.98f, z, 4.42f, .07f, .24f);
                }
                for (int i = -4; i <= 4; ++i)
                {
                    float z = 3.88f * i;
                    Box(Hull, 22.058f, 2.44f, z, .115f, 4.65f, 3.65f);
                    Box(Glass, 22, 2.81f, z, .096f, 3.27f, 3.38f);
                    Box(Trim, 21.942f, 2.25f, z, .055f, .18f, 3.14f);
                    Box(Mint, 21.925f, 3.81f, z, .077f, .102f, 2.73f);
                    Box(White, 22, .76f, z, .12f, .41f, 3.37f);
                }
                Solid(22, 2.34f, 0, .14f, 4.68f, 35.36f);

                for (int k = -1; k <= 1; k += 2)
                {
                    float z = k * 6.58f;
                    for (int j = -1; j <= 1; j += 2)
                    {
                        float x = 16.98f + j * 3.51f;
                        Solid(x, 2.69f, z, 3.22f, 5.38f, 1.02f);
                        Box(White, x, 2.69f, z, 3.22f, 5.38f, 1.02f, bevel: .13f, lip: .035f);
                        Box(Cell, x, 2.01f, z, 2.85f, 3.45f, 1.1f, bevel: .12f, lip: .055f);
                        Box(j < 0 ? Gold : Trim, x, 1.34f, z, 2.86f, .45f, 1.15f);
                        Box(Ink, x - j * 1.41f, 1.67f, z, .25f, 3.34f, 1.18f);
                    }
                    Solid(16.98f, 4.37f, z, 3.8f, 2f, 1.02f);
                    Box(Hull, 16.98f, 4.37f, z, 3.8f, 2f, 1.02f, bevel: .13f, lip: .05f, underside: true);
                    Box(Lamp, 16.98f, 3.4f, z, 3.46f, .11f, 1.11f);
                }
                for (int k = -1; k <= 1; k += 2)
                {
                    Vector3 p = V(side * 16.98f, 0, k * 6.58f);
                    for (int j = 0; j < 2; ++j)
                    {
                        Set(p, j * 180);
                        Panel(side > 0 ? "A-01" : "B-02", Gold, Ink, 0, 4.07f, -.581f, 2.98f, .73f, .11f);
                    }
                    VaultSafe(V(16.93f * side, 0, k * 11.14f), 0, 4.58f, 2.62f, 2.36f);
                }
                VaultSafe(V(17.1f * side, 0, 0), 90, 4.28f, 2.33f, 2.18f);

                Set(V(10.78f * side, 0, 0), side * 90);
                Panel(side > 0 ? "EAST" : "WEST", Ink, White, 0, 1.99f, -1.413f, 2.39f, .64f, .095f);
            }

            // Modular steel cassettes. Recess the drawer faces inside the collision outline.
            void VaultSafe(Vector3 p, int yaw, float w, float h, float d)
            {
                Set(p, yaw);
                Solid(0, h * .5f, 0, w, h, d);
                float body = h - .35f;
                Box(Ink, 0, .1f, 0, w, .2f, d, .08f);
                Box(Hull, 0, .2f + .5f * body, 0, w - .04f, body, d - .17f, .075f);
                Box(h > 1 ? Pale : Gold, 0, h - .075f, 0, w, .15f, d, bevel: .10f, lip: .035f);
                int rows = h > 1 ? 3 : 1;
                float step = body / rows;
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(White, k * (.5f * w - .225f), .2f + body * .5f, 0, .26f, body, d - .02f);
                    Box(Gold, k * (.5f * w - .036f), .2f + .66f * body, 0, .091f, .22f * body, d - .31f);
                    if (w > 4)
                    {
                        // The larger cabinets have single vault doors and three-spoke handles.
                        float mid = .2f + .5f * body;
                        Box(Edge, 0, mid, k * (.5f * d - .113f), w - .84f, body - .16f, .11f);
                        Box(Cell, .46f * k, mid, k * (.5f * d - .067f), w - 2, body - .31f, .074f);
                        Box(White, -1.14f * k, mid, k * (.5f * d - .057f), .52f, body - .32f, .083f);
                        for (int i = -1; i <= 1; ++i)
                            Box(Ink, -1.14f * k, mid + .24f * i, k * (.5f * d - .028f), .38f, .091f, .081f);
                        Vector3 hinge = P(.46f * k, mid, k * (.5f * d - .038f));
                        Set(hinge, yaw);
                        Quaternion wheel = frame * Quaternion.Euler(k * 90, 0, 0);
                        frame = wheel;
                        Ring(Ink,-.021f,.625f,.193f,.059f,24);
                        Ring(Gold,.016f,.56f,.115f,.078f,24);
                        Ring(White,.094f,.54f,.038f,.012f,24);
                        for (int j=0;j<12;j++)
                        {
                            frame=wheel*Turn(j*30);
                            Box(j%3==0?Lamp:Edge,.604f,.044f,0,.093f,.037f,.042f);
                        }
                        frame=wheel;
                        for (int i = 0; i < 3; ++i)
                        {
                            frame = wheel * Turn(i * 120);
                            Box(Pale, .25f, .042f, 0, .49f, .05f, .102f);
                        }
                        FoundryDrum(Ink,Up*.035f,.083f,.172f,.156f,12,true);
                        FoundryDrum(Gold,Up*.118f,.046f,.101f,.076f,6,true);
                        Set(p, yaw);
                        continue;
                    }
                    for (int j = 0; j < rows; ++j)
                    {
                        float y = .2f + (j + .5f) * step;
                        Box(j == rows - 1 ? White : Edge, 0, y, k * (.5f * d - .092f),
                            w - .84f, step - .075f, .11f);
                        Box(Ink, 0, y, k * (.5f * d - .048f), .37f * w, .215f, .084f);
                        Box(j == rows - 1 ? Gold : Trim, 0, y, k * (.5f * d - .018f),
                            .23f * w, .109f, .073f);
                        float front=k*(.5f*d+.02f);
                        Box(Steel,0,y-.019f,front,.204f*w,.085f,.066f,.025f,lip:.017f);
                        for(int n=-1;n<=1;n+=2)
                        {
                            float x=(w*.5f-.562f)*n;
                            Box(Hull,x,y,front-.065f*k,.17f,step*.66f,.113f,.048f,lip:.033f);
                            Box(Gold,x,y+.06f,front,.111f,.076f,.041f,.017f);
                        }
                    }
                }
            }
        }
    }
}
