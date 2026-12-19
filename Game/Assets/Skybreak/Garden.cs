using UnityEngine;

namespace Skybreak
{
    public static partial class Arena
    {
        sealed partial class Station
        {
            // EDEN 31. The caller supplies the apron, bakes signs and transforms starts once.
            // Menu in arena space: eye (8.7, 3.6, -11.8), target (-5.6, 4.5, -1), vertical FOV 58.
            Vector3[] Garden()
            {
                GardenOrchard();
                GardenDome();
                Finish("EDEN / Arboretum");

                for (int end = 0; end < 2; ++end)
                {
                    int side = end == 0 ? 1 : -1;
                    GardenLab(side);
                    Finish(side > 0 ? "EDEN / Fern lab" : "EDEN / Seed lab");
                    GardenCourt(side);
                    Finish(side > 0 ? "EDEN / North nursery" : "EDEN / South nursery");
                }

                // Each pair of opposite bays is related by a half-turn. Slot 6 has
                // a straight approach through the gap between the two garden rooms.
                return new[] {
                    V(10.1f, 0, 16.6f), V(0, 0, 16.4f), V(-10.2f, 0, 16.4f),
                    V(21, 0, 13.55f), V(-21, 0, 13.55f),
                    V(-10.1f, 0, -16.6f), V(0, 0, -16.4f), V(10.2f, 0, -16.4f),
                    V(-21, 0, -13.55f), V(21, 0, -13.55f)
                };
            }

            // Sloping architectural sheets and their ray hulls use the same frame.
            void GardenPane(int c, Vector3 p, Vector3 size, Quaternion turn)
            {
                Box(c, p.x, p.y, p.z, size.x, size.y, size.z, tilt: turn);
                HullBox(origin + frame * p, size, frame * turn);
            }

            // A folded leaf has a dark underside and a ridge that catches the sun.
            // Triangles are emitted directly into the station's opaque paint mesh.
            void GardenLeaf(Vector3 basePoint, Vector3 dir, float length, float lift, int c)
            {
                Vector3 rootPoint = origin + frame * basePoint;
                Vector3 along = frame * dir * length;
                Vector3 side = Vector3.Cross(Up, along) * .27f;
                Vector3 tip = rootPoint + along + Up * lift;
                Vector3 middle = rootPoint + along * .45f + Up * (lift * .76f);
                Vector3 ridge = middle + Up * (length * .14f);
                Vector3 left = middle - side, right = middle + side;
                Batch b = Surface(c);
                b.Face(c, rootPoint, left, ridge, ridge, true, .08f, .74f);
                b.Face(c, ridge, left, tip, tip, true, .74f, 1);
                b.Face(c, rootPoint, ridge, right, right, true, .1f, 1);
                b.Face(c, ridge, tip, right, right, true);
                b.Face(c, rootPoint, right, tip, tip, true, .12f, .44f);
                b.Face(c, rootPoint, tip, left, left, true, .12f, .44f);
            }

            void GardenSprig(float x, float y, float z, float scale, int flower)
            {
                Vector3 foot = V(x, y - .025f, z);
                for (int n = 0; n < 7; ++n)
                {
                    Vector3 dir = Rad(x * 3 + z * 2 + n * 2.4f);
                    GardenLeaf(foot, dir, scale * (.82f - n * .076f),
                        scale * (.33f + n * .132f), n == 6 ? flower : Teal);
                }
            }

            // Two offset polygon rings give each clump a faceted, asymmetric silhouette.
            void GardenCrown(Vector3 center, float r, float h, float angle, int c)
            {
                const int sides = 7;
                Vector3 p = origin + frame * center;
                Vector3 top = p + Up * h + Rad(angle) * (.22f * r);
                Vector3 bottom = p - Up * h;
                Batch b = Surface(c);
                Vector3 low = default, high = default;
                for (int i = 0; i <= sides; ++i)
                {
                    int j = i % sides;
                    float a = angle + j * (2 * Mathf.PI / sides);
                    Vector3 u = p + Rad(a) * (r * (j % 3 == 0 ? .84f : 1)) - Up * (.26f * h);
                    Vector3 v = p + Rad(a + .4f) * (.79f * r) + Up * ((j % 2 == 0 ? .52f : .37f) * h);
                    if (i > 0)
                    {
                        b.Face(c, bottom, low, u, u, true, .05f, .27f);
                        b.Face(c, low, high, u, u, true, .26f, .68f);
                        b.Face(c, u, high, v, v, true, .34f, .86f);
                        b.Face(c, high, top, v, v, true, .72f, 1);
                    }
                    low = u;
                    high = v;
                }
            }

            // The trunk is solid up to the fork. Branches and soft foliage stay
            // overhead or inside the footprint of a non-vaultable planter.
            void GardenTree(float x, float y, float z, float scale, float phase, bool specimen)
            {
                float trunk = scale * .51f, rise = scale * 2.72f;
                Solid(x, y + rise * .5f, z, trunk, rise, trunk);
                Box(Rust, x, y + rise * .5f, z, trunk, rise, trunk, trunk * .18f);
                Box(Gold, x, y + .48f * scale, z, trunk * 1.08f, .085f * scale, trunk * 1.08f, trunk * .2f);
                Vector3 p = V(x, y, z);
                int count = specimen ? 9 : 5;
                for (int j = 0; j < count; ++j)
                {
                    float a = phase + j * 2.4f;
                    Vector3 dir = Rad(a);
                    float height = 2.21f + j * (specimen ? .115f : .17f);
                    float radius = (j % 2 == 0 ? 1.41f : 1.08f) * (specimen ? 1.12f : .94f);
                    Vector3 elbow = p + (dir * (radius * .54f) + Up * (height - .62f)) * scale;
                    Vector3 tip = p + (dir * radius + Up * height) * scale;
                    Beam(Rust, p + Up * (scale * (height - 1.04f)), elbow, scale * .21f, scale * .21f);
                    Beam(Rust, elbow - dir * (.06f * scale), tip, scale * .13f, scale * .13f);
                    GardenCrown(tip, scale * 1.05f, scale * .65f, a, Teal);
                    // New growth and flowering tips break up the outer contour.
                    GardenCrown(tip + (dir * .52f + Up * .32f) * scale,
                        scale * .57f, scale * .39f, a + 1, j % 4 == 1 ? Orange : Teal);
                    if (j % 2 == 0)
                        GardenCrown(tip + (dir * .95f - Up * .1f) * scale,
                            scale * .24f, scale * .19f, a, Gold);
                }
                GardenCrown(p + Up * (scale * 3.22f), scale * 1.35f, scale * .84f, phase, Teal);
            }

            // Porcelain hydroponic beds have a timber waist, a recessed soil
            // insert and a continuous rim. Short beds are flush, walkable seats.
            void GardenBed(float x, float z, float w, float d, float h, bool grow)
            {
                Solid(x, .5f * h, z, w, h, d);
                Box(Hull, x, .09f, z, w - .06f, .18f, d - .06f, .1f);
                Box(White, x, h * .5f - .04f, z, w, h - .44f, d, .105f);
                Box(Rust, x, h - .2f, z, w - .03f, .12f, d - .03f, .1f);
                Box(grow ? Pale : Rust, x, h - .07f, z, w, .14f, d, .1f);
                for (int k = -1; k <= 1; k += 2)
                {
                    float face = z + k * d * .5f;
                    Box(Teal, x, h * .48f, face, w * .61f, .17f, .04f);
                    Box(Gold, x - k * w * .33f, h * .48f, face, w * .026f, .17f, .045f);
                }
                if (!grow) return;
                Box(Hull, x, h - .018f, z, w - .25f, .07f, d - .25f, .12f);
                int count = Mathf.Max(2, Mathf.RoundToInt(w / .75f));
                for (int i = 0; i < count; ++i)
                {
                    float u = x + (i + .5f - count * .5f) * ((w - .26f) / count);
                    for (int k = -1; k <= 1; k += 2)
                        GardenSprig(u, h, z + k * (d * .5f - .44f), .46f + .075f * ((i + k + 2) % 3),
                            (i + k) % 3 == 0 ? Gold : Orange);
                }
            }

            void GardenOrchard()
            {
                Set(Vector3.zero);
                GardenBed(0, 0, 4.6f, 4.6f, 1.53f, true);
                GardenTree(0, 1.54f, 0, 1.98f, .37f, true);
                for (int n = 0; n < 4; ++n)
                {
                    Set(Vector3.zero, n * 90);
                    if (n % 2 != 0)
                        for (int j = -1; j <= 1; ++j)
                            GardenSprig(j * 1.08f, 1.53f, -1.89f, .7f, Gold);
                    Panel("EDEN", Teal, White, 0, .75f, -2.351f, 2.28f, .63f, .1f);

                    // Four piers leave an open cross and a full inner walking loop.
                    const float r = 5.4f;
                    Solid(r, 2.72f, r, 1.56f, 5.44f, 1.56f);
                    Box(Hull, r, .14f, r, 1.56f, .28f, 1.56f, .11f);
                    Box(Teal, r, 1.27f, r, 1.54f, 1.98f, 1.54f, .1f);
                    Box(Glass, r, 3.67f, r, 1.52f, 2.82f, 1.52f, .09f);
                    Box(Rust, r, 5.24f, r, 1.72f, .32f, 1.72f, .11f);
                    for (int k = -1; k <= 1; k += 2)
                    {
                        Box(White, r + k * .59f, 2.7f, r, .18f, 4.97f, 1.61f, .043f);
                        Box(Pale, r, 3.26f, r + k * .74f, 1.53f, .092f, .09f);
                        Box(Gold, r, 2.25f, r + k * .77f, 1.54f, .11f, .06f);
                        Box(Trim, r + k * .754f, 3.69f, r, .047f, 2.51f, .16f);
                    }
                    GardenBed(7.64f, r, 2.92f, 1.5f, .92f, false);
                }
            }

            void GardenDome()
            {
                Set(Vector3.zero);
                // The pale ribs converge at a ventilated oculus. Stepped, tinted
                // clerestory panes leave the middle bay open to sky and sunlight.
                float[] radius = { 7.64f, 7.26f, 6.26f, 4.9f, 3.26f, 1.67f };
                float[] level = { 5.4f, 7.09f, 8.59f, 9.76f, 10.52f, 10.9f };
                const int bays = 16;
                float half = Mathf.PI / bays;
                for (int i = 0; i < bays; ++i)
                {
                    float a = i * 360f / bays;
                    bool heavy = i % 2 == 0;
                    for (int j = 0; j < radius.Length - 1; ++j)
                    {
                        float run = radius[j] - radius[j + 1], rise = level[j + 1] - level[j];
                        float y = (level[j] + level[j + 1]) * .5f;
                        float r = (radius[j] + radius[j + 1]) * .5f;
                        Vector3 mid = Turn(a) * V(0, y, r);
                        float pitch = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
                        Box(heavy ? White : Pale, mid.x, mid.y, mid.z, heavy ? .25f : .145f,
                            heavy ? .29f : .2f, Mathf.Sqrt(run * run + rise * rise) + .055f,
                            tilt: Quaternion.Euler(pitch, a, 0));
                        if (j != 0 && j != 3 && !(j == 1 && heavy)) continue;
                        // Chord, not radius, sets the local plane between two ribs.
                        float azimuth = a + 180f / bays;
                        float dr = run * Mathf.Cos(half);
                        float w = 2 * radius[j + 1] * Mathf.Sin(half) - .11f;
                        Vector3 center = Turn(azimuth) * V(0, y, r * Mathf.Cos(half));
                        GardenPane(j == 3 ? Trim : Glass, center,
                            V(w, .088f, Mathf.Sqrt(dr * dr + rise * rise)),
                            Quaternion.Euler(Mathf.Atan2(rise, dr) * Mathf.Rad2Deg, azimuth, 0));
                    }
                }
                Ring(White, 5.27f, 7.83f, .42f, .32f, bays);
                Ring(Rust, 5.58f, 7.89f, .46f, .14f, bays);
                Ring(Gold, 5.32f, 7.86f, .075f, .09f, bays);
                Ring(Pale, 7.02f, 7.37f, .27f, .15f, bays);
                Ring(White, 9.69f, 5.07f, .31f, .18f, bays);
                Ring(Rust, 10.74f, 1.91f, .39f, .36f, bays);
                Ring(Gold, 11.09f, 1.98f, .53f, .13f, bays);
                // A hanging fascia at each entrance, clear of the standing jump envelope.
                for (int n = 0; n < 4; ++n)
                {
                    Set(Vector3.zero, n * 90);
                    Solid(0, 4.81f, -7.46f, 3.52f, 1.03f, .25f);
                    Box(Rust, 0, 4.81f, -7.46f, 3.52f, 1.03f, .25f, .055f);
                    Panel("EDEN", Teal, White, 0, 4.8f, -7.621f, 3.22f, .89f, .08f);
                    Box(Lamp, 0, 4.28f, -7.46f, 2.1f, .044f, .105f);
                }
            }

            // Local +X faces the edge. The gallery is continuous from either
            // approach, with a centre drop and an independent ground route outside.
            void GardenLab(int side)
            {
                Set(V(side * 17.4f, 0, 0), side > 0 ? 0 : 180);
                int accent = side > 0 ? Teal : Orange;
                Solid(0, .8f, 0, 6, 1.6f, 8.8f);
                Box(Hull, 0, .69f, 0, 6, 1.38f, 8.8f);
                Box(Pale, 0, 1.49f, 0, 6, .22f, 8.8f, openTop: true);
                Quad(Rust, V(-3, 1.6f, -4.4f), V(-3, 1.6f, 4.4f), V(3, 1.6f, 4.4f), V(3, 1.6f, -4.4f));
                for (int k = -1; k <= 1; k += 2)
                {
                    GardenSlope(k);
                    for (int j = -2; j <= 2; ++j)
                    {
                        Box(accent, k * 2.999f, .75f, j * 1.71f, .046f, .94f, 1.61f, .014f);
                        Box(Pale, k * 3.021f, 1.09f, j * 1.71f, .045f, .065f, 1.21f);
                    }
                    for (int s = -1; s <= 1; s += 2)
                    {
                        float post = k * 2.72f, end = s * 3.96f;
                        Solid(post, 3.47f, end, .56f, 3.74f, .78f);
                        Box(White, post, 3.47f, end, .56f, 3.74f, .78f, .07f);
                        Box(accent, post, 2.23f, end, .596f, 1.19f, .81f, .075f);
                        Box(Gold, post, 2.91f, end, .6f, .11f, .82f, .07f);
                    }
                    Box(Rust, k * 2.72f, 5.38f, 0, .46f, .26f, 9.44f);
                    // Two waist rails with an opening between them at z = 0.
                    Solid(-2.57f, 2.05f, k * 2.48f, .86f, .9f, 2.18f);
                    Box(Teal, -2.57f, 1.98f, k * 2.48f, .86f, .76f, 2.18f, .068f);
                    Box(White, -2.57f, 2.43f, k * 2.48f, .88f, .14f, 2.19f, .065f);
                }
                // The enclosed growth chamber breaks the long view along the deck.
                Solid(1.96f, 3.46f, 0, 2.08f, 3.72f, 4.24f);
                Box(White, 1.96f, 2.09f, 0, 2.08f, .98f, 4.24f, .085f);
                Box(Glass, 1.96f, 3.79f, 0, 2.07f, 2.42f, 4.23f, .08f);
                Box(accent, 1.96f, 5.16f, 0, 2.08f, .32f, 4.24f, .08f);
                for (int j = -2; j <= 2; ++j)
                {
                    Box(Pale, .927f, 3.79f, j, .077f, 2.45f, .09f);
                    if (j < 2) Box(Trim, .917f, 4.69f, j + .5f, .04f, .21f, .89f);
                }
                // Outer planter screens opposing spawns without closing the bypass.
                Solid(3.63f, 1.52f, 0, 1.26f, 3.04f, 3.08f);
                Box(Teal, 3.63f, 1.42f, 0, 1.26f, 2.84f, 3.08f, .1f);
                Box(Pale, 3.63f, 2.94f, 0, 1.26f, .2f, 3.08f, .1f);
                for (int i = -1; i <= 1; ++i)
                    GardenSprig(3.62f, 3.04f, .89f * i, .72f, Orange);

                // Barrel vault with a long daylight slot down the ridge.
                for (int i = 0; i < 8; ++i)
                {
                    float a = i * Mathf.PI / 8, b = (i + 1) * Mathf.PI / 8;
                    Vector3 start = V(2.72f * Mathf.Cos(a), 5.36f + 2.31f * Mathf.Sin(a), 0);
                    Vector3 stop = V(2.72f * Mathf.Cos(b), 5.36f + 2.31f * Mathf.Sin(b), 0);
                    Vector3 p = (start + stop) * .5f, delta = stop - start;
                    Quaternion rot = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
                    if (i != 3 && i != 4)
                        GardenPane(i % 3 == 0 ? Trim : Glass, p, V(delta.magnitude, .09f, 9.17f), rot);
                    for (int j = -2; j <= 2; ++j)
                        Box(j % 2 == 0 ? White : Pale, p.x, p.y, j * 2.25f,
                            delta.magnitude + .056f, .205f, .2f, tilt: rot);
                    Box(White, start.x, start.y, 0, .144f, .154f, 9.28f);
                }

                // Follow the raised approach with a continuous, visible windscreen.
                // The top is 1.72 m above the deck. Its ends run past both toes.
                Solid(6.35f, 2.48f, 0, .4f, 1.68f, 26);
                Box(Glass, 6.35f, 2.42f, 0, .39f, 1.56f, 26);
                Box(White, 6.35f, 3.26f, 0, .44f, .12f, 26.06f);
                for (int i = -4; i <= 4; ++i)
                    Box(Pale, 6.35f, 2.43f, 3.2f * i, .46f, 1.59f, .15f);
                Box(Trim, 6.15f, 2.96f, 0, .036f, .11f, 25.94f);
                Set(V(17.4f * side, 0, 0), side * 90);
                Panel(side > 0 ? "FERN" : "SEED", accent, White, 0, 3.7f, .827f, 3.78f, 1.09f, .147f);
            }

            void GardenSlope(int end)
            {
                const float run = 7.2f, rise = 1.6f;
                Quaternion slope = Quaternion.Euler(end * Mathf.Atan2(rise, run) * Mathf.Rad2Deg, 0, 0);
                Vector3 top = V(0, rise * .5f, end * 8);
                Vector3 body = top - slope * Up;
                HullBox(origin + frame * body, V(6, 2, Mathf.Sqrt(run * run + rise * rise)), frame * slope);
                Vector3 center = origin + frame * top;
                Contact(center.x, center.z, 6, run);
                // Split the walking plane into flush edging strips. The triangular
                // end faces close the exposed sides down to the apron.
                for (int i = -1; i <= 1; ++i)
                {
                    float left = i < 0 ? -3 : i == 0 ? -2.77f : 2.77f;
                    float right = i < 0 ? -2.77f : i == 0 ? 2.77f : 3;
                    if (end < 0) (left, right) = (right, left);
                    Quad(i == 0 ? Rust : Pale, V(left, rise, end * 4.4f), V(left, 0, end * 11.6f),
                         V(right, 0, end * 11.6f), V(right, rise, end * 4.4f));
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 a = P(s * 3, 0, end * 4.4f);
                    Vector3 b = P(s * 3, rise, end * 4.4f);
                    Vector3 c = P(s * 3, 0, end * 11.6f);
                    if (s == end) Surface(Hull).Face(Hull, a, b, c, c, true);
                    else Surface(Hull).Face(Hull, c, b, a, a, true);
                }
            }

            void GardenCourt(int side)
            {
                int yaw = side > 0 ? 0 : 180;
                Set(Vector3.zero, yaw);
                GardenBed(2.93f, 9.68f, 3.33f, 1.52f, .92f, false);
                GardenBed(10.25f, 10.18f, 4.66f, 1.63f, 2.09f, true);
                GardenBed(-10.44f, 9.52f, 4.72f, 1.72f, 1.94f, true);
                GardenBed(10.75f, -4.06f, 3.07f, 1.48f, 1.94f, true);

                // A high grove between the inner orbit and the lab's walk-up.
                Set(V(side * 11.22f, 0, side * 1.82f), yaw + 90);
                GardenBed(0, 0, 4.14f, 2.04f, 2.55f, true);
                GardenTree(0, 2.56f, 0, 1.22f, .85f, false);

                // Alternate open planting and sheltered specimen cabinets. These
                // partitions break lateral sightlines across the five spawn bays.
                Set(V(side * -5.65f, 0, side * 15.57f), yaw + 90);
                GardenBed(0, 0, 4.54f, 1.98f, 2.43f, true);
                GardenTree(0, 2.44f, 0, 1.34f, 1.75f, false);
                for (int k = -1; k <= 1; k += 2)
                {
                    Set(V(side * k * 14.47f, 0, side * 14.77f), yaw + 90);
                    GardenBed(0, 0, 4.24f, 1.85f, 2.48f, true);
                    if (k > 0)
                        GardenTree(0, 2.49f, 0, 1.04f, .22f, false);
                    else
                        for (int j = -1; j <= 1; ++j)
                            GardenCrown(V(1.14f * j, 2.76f, 0), .76f, j == 0 ? .98f : .63f, j, Teal);
                }
                Set(V(side * 5.46f, 0, side * 15.62f), yaw);
                GardenShelter(side);
            }

            void GardenShelter(int side)
            {
                // A butterfly roof drains toward the spine of the seed library.
                Solid(0, 2.12f, 0, 1.62f, 4.24f, 4.51f);
                Box(Hull, 0, .15f, 0, 1.62f, .3f, 4.51f, .09f);
                Box(White, 0, 1.08f, 0, 1.6f, 1.56f, 4.5f, .085f);
                Box(Glass, 0, 2.83f, 0, 1.61f, 1.94f, 4.49f, .075f);
                Box(Rust, 0, 4.02f, 0, 1.63f, .44f, 4.52f, .08f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(Teal, 0, 1.02f, k * 2.246f, 1.32f, .96f, .06f);
                    Box(Pale, k * .8f, 2.87f, 0, .063f, .12f, 4.48f);
                    for (int j = -2; j <= 2; ++j)
                    {
                        Box(Pale, k * .78f, 2.83f, j * 1.04f, .12f, 1.98f, .082f);
                        if (j < 2)
                        {
                            Box(Trim, k * .8f, 3.47f, j * 1.04f + .52f, .042f, .17f, .86f);
                            Box(Teal, k * .792f, 1.21f, j * 1.04f + .52f, .081f, .73f, .93f);
                        }
                    }
                    Quaternion tilt = Quaternion.Euler(0, 0, 10 * k);
                    GardenPane(Teal, V(k * 1.94f, 4.53f, 0), V(3.94f, .16f, 5.91f), tilt);
                    Box(White, k * 3.85f, 4.87f, 0, .15f, .29f, 6.09f);
                    for (int j = -1; j <= 1; ++j)
                    {
                        Box(White, k * 1.94f, 4.53f, j * 2.918f, 3.96f, .27f, .19f, tilt: tilt);
                        Beam(Rust, V(k * .73f, 3.88f, j * 2.09f), V(k * 2.61f, 4.63f, j * 2.09f), .16f, .15f);
                    }
                    Box(Lamp, k * 2.53f, 4.55f, 0, .13f, .07f, 2.23f);
                }
                Panel(side > 0 ? "LAB A" : "LAB B", Teal, White, 0, 2.73f, -2.293f,
                    1.45f, .53f, .093f, 4);
            }
        }
    }
}
