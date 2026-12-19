using System;
using System.Collections.Generic;
using UnityEngine;

namespace Skybreak
{
    /// <summary>Runtime, main-thread navigation for Relay 09. All positions are at the feet.</summary>
    public sealed class ArenaNav
    {
        const float Pitch = 0.4f, MinX = -24f, MinZ = -20f;
        const int Width = 120, Depth = 100, Mask = 1 << 0;
        const float Radius = 0.36f, Height = 1.8f, Step = 0.32f, MinUp = 0.7071f;
        const float Diagonal = 1.41421356f;
        const QueryTriggerInteraction Ignore = QueryTriggerInteraction.Ignore;
        static readonly Vector3 Bottom = Vector3.up * (Radius + Step + 0.004f);
        static readonly Vector3 Top = Vector3.up * (Height - Radius - 0.003f);

        // Zero is the null link. A column can contain the road, a bridge and its roof.
        struct Node
        {
            public Vector3 point;
            public int cell, below, region;
            public float riseX, riseZ, penalty;
        }

        sealed class Agent
        {
            public readonly int[] path;
            public int cursor, destination, region, stalls;
            public Vector3 requested, endpoint, last, sample, escape;
            public float seen, sampleAt, retryAt, pullAt, escapeUntil;
            public Agent(int capacity) { path = new int[capacity]; }
        }

        readonly Dictionary<int, Agent> agents = new Dictionary<int, Agent>(8);
        readonly int[] columns = new int[Width * Depth];
        Node[] nodes;
        int count;
        // E, N, W, S, then NE, NW, SW, SE. Diagonals require both adjoining routes.
        int[] links;

        // Shared A* scratch. A positive stamp denotes an open node, a negative one a closed node.
        int[] stamp, parent, heap, slot;
        float[] cost, priority;
        int search, heapCount;

        public void Bake(Vector3[] spawns)
        {
            agents.Clear();
            count = search = 0;
            Array.Clear(columns, 0, columns.Length);
            nodes = new Node[columns.Length + 1];
            float ceiling = 32f, floor = -4f;
            if (spawns != null)
                foreach (Vector3 p in spawns)
                {
                    ceiling = Mathf.Max(ceiling, p.y + 12f);
                    floor = Mathf.Min(floor, p.y - 4f);
                }

            Physics.SyncTransforms();
            var hits = new RaycastHit[16];
            for (int cell = 0; cell < columns.Length; cell++)
            {
                var origin = new Vector3(MinX + (cell % Width + 0.5f) * Pitch, ceiling,
                                         MinZ + (cell / Width + 0.5f) * Pitch);
                int n;
                while ((n = Physics.RaycastNonAlloc(origin, Vector3.down, hits,
                            ceiling - floor, Mask, Ignore)) == hits.Length)
                    Array.Resize(ref hits, hits.Length * 2);

                for (int k = 0; k < n; k++)
                {
                    Vector3 normal = hits[k].normal;
                    if (normal.y < MinUp) continue;
                    Vector3 p = hits[k].point;
                    // Lift only the lower hemisphere so climbable curbs don't block a cell.
                    if (Physics.CheckCapsule(p + Bottom, p + Top, Radius, Mask, Ignore)) continue;
                    AddSurface(cell, p, normal);
                }
            }

            int size = count + 1;
            links = new int[size * 8];
            stamp = new int[size];
            parent = new int[size];
            heap = new int[size];
            slot = new int[size];
            cost = new float[size];
            priority = new float[size];
            BuildLinks();
            LabelRegions();
        }

        void AddSurface(int cell, Vector3 p, Vector3 normal)
        {
            // Overlapping floor pieces / trim are common. Keep the highest support in a step.
            int i = columns[cell];
            for (; i != 0; i = nodes[i].below)
                if (Mathf.Abs(nodes[i].point.y - p.y) <= Step + 0.001f)
                {
                    if (nodes[i].point.y >= p.y) return;
                    break;
                }
            if (i == 0)
            {
                if (++count == nodes.Length) Array.Resize(ref nodes, nodes.Length * 2);
                i = count;
                nodes[i].cell = cell;
                nodes[i].below = columns[cell];
                columns[cell] = i;
            }
            nodes[i].point = p;
            nodes[i].riseX = -Pitch * normal.x / normal.y;
            nodes[i].riseZ = -Pitch * normal.z / normal.y;
        }

        void BuildLinks()
        {
            for (int i = 1; i <= count; i++)
            {
                int c = nodes[i].cell;
                if (c % Width + 1 < Width) Connect(i, columns[c + 1], 0);
                if (c + Width < columns.Length) Connect(i, columns[c + Width], 1);
            }
            for (int i = 1; i <= count; i++)
            {
                int offset = i * 8;
                for (int d = 0; d < 4; d++)
                {
                    int other = (d + 1) & 3;
                    int a = links[offset + d], b = links[offset + other];
                    int end = links[a * 8 + other];
                    if (end != 0 && end == links[b * 8 + d] &&
                        Mathf.Abs(nodes[i].point.y - nodes[end].point.y) <= Pitch * Diagonal + 0.002f)
                        links[offset + d + 4] = end;
                    else
                        nodes[i].penalty += 0.16f;
                }
            }
        }

        void Connect(int i, int j, int axis)
        {
            for (; j != 0; j = nodes[j].below)
            {
                float delta = nodes[j].point.y - nodes[i].point.y;
                float a = axis == 0 ? nodes[i].riseX : nodes[i].riseZ;
                float b = axis == 0 ? nodes[j].riseX : nodes[j].riseZ;
                float rise = delta > 0 ? Mathf.Max(a, b) : -Mathf.Min(a, b);
                if (Mathf.Abs(delta) > Step + 0.001f && Mathf.Abs(delta) > rise + 0.002f) continue;

                // Check both ends of the shared edge. A ramp's side can exceed the step
                // limit even where its centre is low enough to enter from the ground.
                float across = axis == 0 ? nodes[i].riseZ - nodes[j].riseZ
                                         : nodes[i].riseX - nodes[j].riseX;
                if (Mathf.Abs(delta - (a + b) * 0.5f) + Mathf.Abs(across) * 0.5f > Step + 0.001f)
                    continue;
                links[i * 8 + axis] = j;
                links[j * 8 + axis + 2] = i;
                return;
            }
        }

        void LabelRegions()
        {
            int region = 0;
            for (int seed = 1; seed <= count; seed++)
            {
                if (nodes[seed].region != 0) continue;
                int head = 0, tail = 0;
                heap[tail++] = seed;
                nodes[seed].region = ++region;
                while (head < tail)
                {
                    int offset = heap[head++] * 8;
                    for (int d = 0; d < 8; d++)
                    {
                        int n = links[offset + d];
                        if (n == 0 || nodes[n].region != 0) continue;
                        nodes[n].region = region;
                        heap[tail++] = n;
                    }
                }
            }
        }

        static int GridX(float x) => Mathf.FloorToInt((x - MinX) / Pitch);
        static int GridZ(float z) => Mathf.FloorToInt((z - MinZ) / Pitch);

        // Expand only as far as necessary. A target inside cover or on an isolated box
        // is projected onto the nearest surface in the bot's own connected component.
        int Nearest(Vector3 p, int from)
        {
            int region = nodes[from].region;
            int cx = Mathf.Clamp(GridX(p.x), 0, Width - 1);
            int cz = Mathf.Clamp(GridZ(p.z), 0, Depth - 1);
            int best = 0;
            float distance = float.PositiveInfinity;
            for (int r = 0; r < Width; r++)
            {
                int left = cx - r, right = cx + r, bottom = cz - r, top = cz + r;
                for (int z = Mathf.Max(0, bottom); z <= Mathf.Min(Depth - 1, top); z++)
                {
                    int stride = (z == bottom || z == top || r == 0) ? 1 : 2 * r;
                    for (int x = left; x <= right; x += stride)
                    {
                        if ((uint)x >= Width) continue;
                        for (int i = columns[z * Width + x]; i != 0; i = nodes[i].below)
                        {
                            if (region != 0 && nodes[i].region != region) continue;
                            Vector3 delta = nodes[i].point - p;
                            float score = delta.sqrMagnitude + 2f * delta.y * delta.y;
                            // Keep the containing cell at shared boundaries. For equally
                            // close detours around a box, prefer the bot's side.
                            if (score + 0.00005f >= distance)
                            {
                                if (from == 0 || score > distance + 0.00005f || InCell(best, p)) continue;
                                Vector3 origin = nodes[from].point;
                                if ((nodes[i].point - origin).sqrMagnitude >=
                                    (nodes[best].point - origin).sqrMagnitude) continue;
                            }
                            distance = score;
                            best = i;
                        }
                    }
                }
                float bound = (r + 0.5f) * Pitch;
                if (distance <= bound * bound) break;
            }
            return best;
        }

        float Estimate(int i, int goal)
        {
            int a = nodes[i].cell, b = nodes[goal].cell;
            int x = Mathf.Abs(a % Width - b % Width), z = Mathf.Abs(a / Width - b / Width);
            return Mathf.Max(x, z) + (Diagonal - 1f) * Mathf.Min(x, z)
                 + 0.5f * Mathf.Abs(nodes[i].point.y - nodes[goal].point.y);
        }

        void PushOrLower(int i)
        {
            int k = stamp[i] == search ? slot[i] : ++heapCount;
            stamp[i] = search;
            while (k > 1 && priority[i] < priority[heap[k / 2]])
            {
                heap[k] = heap[k / 2];
                slot[heap[k]] = k;
                k /= 2;
            }
            heap[k] = i;
            slot[i] = k;
        }

        int Pop()
        {
            int first = heap[1], last = heap[heapCount--], k = 1;
            while (k * 2 <= heapCount)
            {
                int child = k * 2;
                if (child < heapCount && priority[heap[child + 1]] < priority[heap[child]]) child++;
                if (priority[last] <= priority[heap[child]]) break;
                heap[k] = heap[child];
                slot[heap[k]] = k;
                k = child;
            }
            heap[k] = last;
            slot[last] = k;
            stamp[first] = -search;
            return first;
        }

        void FindPath(Agent a, int start)
        {
            if (++search == int.MaxValue)
            {
                Array.Clear(stamp, 0, stamp.Length);
                search = 1;
            }
            heapCount = 0;
            cost[start] = priority[start] = 0;
            PushOrLower(start);
            while (heapCount > 0)
            {
                int i = Pop();
                if (i == a.destination)
                {
                    // Reverse storage lets the follower skip any number of visible corners.
                    a.cursor = 0;
                    while (i != start)
                    {
                        a.path[a.cursor++] = i;
                        i = parent[i];
                    }
                    a.path[a.cursor] = start;
                    return;
                }
                for (int d = 0; d < 8; d++)
                {
                    int j = links[i * 8 + d];
                    if (j == 0 || stamp[j] == -search) continue;
                    float next = cost[i] + (d < 4 ? 1f : Diagonal) + nodes[j].penalty
                               + 0.5f * Mathf.Abs(nodes[i].point.y - nodes[j].point.y);
                    if (stamp[j] == search && next >= cost[j]) continue;
                    parent[j] = i;
                    cost[j] = next;
                    priority[j] = next + Estimate(j, a.destination);
                    PushOrLower(j);
                }
            }
            a.cursor = -1;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        bool InCell(int node, Vector3 p)
        {
            int c = nodes[node].cell;
            return GridX(p.x) == c % Width && GridZ(p.z) == c / Width;
        }

        // Trace the cells actually crossed, retaining the surface at every boundary.
        // A clear ray through the air alone would allow cutting across pits or floors.
        bool Trace(int start, Vector3 from, Vector3 to, int end)
        {
            int x = nodes[start].cell % Width, z = nodes[start].cell / Width;
            int tx = GridX(to.x), tz = GridZ(to.z);
            if ((uint)tx >= Width || (uint)tz >= Depth) return false;
            if (!InCell(start, from)) from = nodes[start].point;
            int sx = tx > x ? 1 : -1, sz = tz > z ? 1 : -1;
            int eastWest = sx > 0 ? 0 : 2, northSouth = sz > 0 ? 1 : 3;
            int diagonal = sz > 0 ? (sx > 0 ? 4 : 5) : (sx > 0 ? 7 : 6);
            float dx = Mathf.Abs(to.x - from.x), dz = Mathf.Abs(to.z - from.z);
            float nextX = Mathf.Abs(MinX + (x + (sx > 0 ? 1 : 0)) * Pitch - from.x) * dz;
            float nextZ = Mathf.Abs(MinZ + (z + (sz > 0 ? 1 : 0)) * Pitch - from.z) * dx;
            int node = start;
            while (x != tx || z != tz)
            {
                bool stepX = x != tx && (z == tz || nextX <= nextZ + 0.00001f);
                bool stepZ = z != tz && (x == tx || nextZ <= nextX + 0.00001f);
                int d = stepX ? (stepZ ? diagonal : eastWest) : northSouth;
                node = links[node * 8 + d];
                if (node == 0) return false;
                if (stepX) { x += sx; nextX += Pitch * dz; }
                if (stepZ) { z += sz; nextZ += Pitch * dx; }
            }
            return end == 0 || node == end;
        }

        static bool Wall(Vector3 p, Vector3 direction, float distance, out RaycastHit hit)
        {
            return Physics.CapsuleCast(p + Bottom, p + Top, Radius - 0.003f, direction,
                                       out hit, distance, Mask, Ignore) && hit.normal.y < MinUp;
        }

        bool Visible(int start, Vector3 feet, int end, Vector3 point)
        {
            if (!Trace(start, feet, point, end)) return false;
            Vector3 delta = point - feet;
            float length = delta.magnitude;
            return length < 0.01f || !Wall(feet, delta / length, length, out _);
        }

        Vector3 Waypoint(Agent a, int index) => index == 0 ? a.endpoint : nodes[a.path[index]].point;

        bool Pull(Agent a, int start, Vector3 feet)
        {
            // Bound work at a tight corner, even if the remainder of the route is long.
            for (int k = Mathf.Max(0, a.cursor - 18); k <= a.cursor; k++)
            {
                if (!Visible(start, feet, a.path[k], Waypoint(a, k))) continue;
                a.cursor = k;
                return true;
            }
            return false;
        }

        void Plan(Agent a, int start, Vector3 feet)
        {
            if (Visible(start, feet, a.destination, a.endpoint))
            {
                a.path[0] = a.destination;
                a.cursor = 0;
                return;
            }
            FindPath(a, start);
            if (a.cursor >= 0) Pull(a, start, feet);
        }

        Vector3 Separate(Agent a, int start, Vector3 feet, Vector3 forward, float now)
        {
            Vector3 right = new Vector3(forward.z, 0f, -forward.x);
            float shift = 0f;
            foreach (var entry in agents)
            {
                Agent b = entry.Value;
                if (a == b || now - b.seen > 0.2f || Mathf.Abs(b.last.y - feet.y) > 1.2f) continue;
                Vector3 offset = Flat(b.last - feet);
                float d2 = offset.sqrMagnitude;
                if (d2 > 1.44f || Vector3.Dot(offset, forward) < -0.05f) continue;
                float side = Vector3.Dot(offset, right);
                if (Mathf.Abs(side) > 0.78f) continue;
                // Head-on pairs both pass to their own right.
                shift += (side > 0.05f ? -1f : 1f) * (1.44f - d2) * 1.8f;
            }
            if (Mathf.Abs(shift) < 0.02f) return forward;
            Vector3 steer = (forward + right * Mathf.Clamp(shift, -2f, 2f)).normalized;
            return Trace(start, feet, feet + steer * 0.48f, 0) ? steer : forward;
        }

        Vector3 Escape(Agent a, int start, Vector3 feet, Vector3 desired, int id)
        {
            Vector3 side = new Vector3(desired.z, 0f, -desired.x);
            if (((id ^ a.stalls) & 1) != 0) side = -side;
            Vector3 best = feet;
            float score = float.NegativeInfinity;
            for (int d = 0; d < 8; d++)
            {
                int j = links[start * 8 + d];
                if (j == 0) continue;
                Vector3 offset = Flat(nodes[j].point - feet);
                if (offset.sqrMagnitude < 0.04f) continue;
                Vector3 dir = offset.normalized;
                float s = Vector3.Dot(dir, side) - 0.45f * Vector3.Dot(dir, desired) - nodes[j].penalty;
                if (s <= score || !Visible(start, feet, j, nodes[j].point)) continue;
                score = s;
                best = nodes[j].point;
            }
            return best;
        }

        public Vector3 Steer(int id, Vector3 feet, Vector3 goal)
        {
            if (count == 0) return Vector3.zero;
            int start = Nearest(feet, 0);
            if (start == 0) return Vector3.zero;
            if (!agents.TryGetValue(id, out Agent a))
            {
                a = new Agent(count + 1);
                agents.Add(id, a);
            }

            float now = Time.time;
            int region = nodes[start].region;
            bool reset = region != a.region || now - a.seen > 0.6f || (feet - a.last).sqrMagnitude > 4f;
            a.last = feet;
            a.seen = now;
            if (reset)
            {
                a.region = region;
                a.cursor = -1;
                a.sample = feet;
                a.sampleAt = now + 0.45f;
                a.escapeUntil = 0f;
                a.stalls = 0;
            }

            Vector3 change = goal - a.requested;
            bool replan = a.cursor < 0;
            if (reset || change.sqrMagnitude > 2.25f ||
                (now >= a.retryAt && change.sqrMagnitude > 0.01f))
            {
                int end = Nearest(goal, start);
                if (end == 0) return Vector3.zero;
                replan |= end != a.destination;
                a.destination = end;
                a.requested = goal;
                a.retryAt = now + 0.16f + (id & 3) * 0.017f;
                Vector3 p = nodes[end].point;
                // Prefer the exact foot position, except inside obstacles and off this layer.
                a.endpoint = InCell(end, goal) && Mathf.Abs(goal.y - p.y) <= Pitch &&
                             !Physics.CheckCapsule(goal + Bottom, goal + Top, Radius, Mask, Ignore)
                           ? goal : p;
            }

            if ((goal - feet).sqrMagnitude <= 0.0144f ||
                (Flat(a.endpoint - feet).sqrMagnitude <= 0.0144f &&
                 Mathf.Abs(a.endpoint.y - feet.y) < 0.55f))
            {
                a.sample = feet;
                a.sampleAt = now + 0.45f;
                a.escapeUntil = 0f;
                a.stalls = 0;
                return Vector3.zero;
            }

            if (now < a.escapeUntil)
            {
                Vector3 outwards = Flat(a.escape - feet);
                if (outwards.sqrMagnitude > 0.0121f) return outwards.normalized;
                a.escapeUntil = 0f;
            }

            if (replan || now >= a.pullAt ||
                (a.cursor > 0 && Flat(Waypoint(a, a.cursor) - feet).sqrMagnitude < 0.0625f))
            {
                if (replan || !Pull(a, start, feet)) Plan(a, start, feet);
                a.pullAt = now + 0.09f;
            }
            if (a.cursor < 0) return Vector3.zero;

            Vector3 delta = Flat(Waypoint(a, a.cursor) - feet);
            Vector3 dir = delta.normalized;
            if (now >= a.sampleAt)
            {
                bool stuck = Flat(feet - a.sample).sqrMagnitude < 0.0225f;
                a.sampleAt = now + 0.45f;
                a.sample = feet;
                if (stuck)
                {
                    a.escape = Escape(a, start, feet, dir, id);
                    a.stalls++;
                    a.escapeUntil = now + 0.26f;
                    a.cursor = -1;
                    return Flat(a.escape - feet).normalized;
                }
                a.stalls = 0;
            }

            dir = Separate(a, start, feet, dir, now);
            float distance = Mathf.Min(0.45f, delta.magnitude);
            // At a ramp crest a horizontal probe would hit the side of the landing.
            Vector3 sweep = dir;
            sweep.y = Mathf.Max(0f, (dir.x * nodes[start].riseX + dir.z * nodes[start].riseZ) / Pitch);
            if (distance > 0.01f && Wall(feet, sweep.normalized, distance * sweep.magnitude, out RaycastHit hit))
            {
                Vector3 normal = Flat(hit.normal).normalized;
                Vector3 slide = dir - normal * Vector3.Dot(dir, normal);
                a.pullAt = 0f;
                if (slide.sqrMagnitude > 0.025f)
                {
                    slide = (slide.normalized + normal * 0.12f).normalized;
                    if (Trace(start, feet, feet + slide * distance, 0)) return slide;
                }
                return Flat(nodes[start].point - feet).normalized;
            }
            return dir;
        }

        public void Forget(int id) => agents.Remove(id);
    }
}
