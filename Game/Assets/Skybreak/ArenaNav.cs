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
            public int id, lastNode, cursor, destination, region;
            public Vector3 requested, endpoint, last, escape;
            public float seen, retryAt, pullAt;
            public BotTactics.StuckState stuck;
            public Agent(int capacity) { path = new int[capacity]; }
        }

        readonly Dictionary<int, Agent> agents = new Dictionary<int, Agent>(8);
        readonly List<Agent> agentList = new List<Agent>(8);
        readonly Stack<Agent> agentPool = new Stack<Agent>(8);
        readonly int[] columns = new int[Width * Depth];
        Node[] nodes;
        int count;
        // E, N, W, S, then NE, NW, SW, SE. Diagonals require both adjoining routes.
        int[] links;

        // Shared A* scratch. A positive stamp denotes an open node, a negative one a closed node.
        int[] stamp, parent, heap, slot, trafficStamp;
        float[] cost, priority, trafficPenalty;
        RaycastHit[] bakeHits;
        int search, heapCount, trafficTick;

        static void EnsureIntBuffer(ref int[] buf, int length)
        {
            if (buf == null || buf.Length < length) buf = new int[length];
            else Array.Clear(buf, 0, length);
        }

        static void EnsureFloatBuffer(ref float[] buf, int length)
        {
            if (buf == null || buf.Length < length) buf = new float[length];
            else Array.Clear(buf, 0, length);
        }

        public void Bake(Vector3[] spawns)
        {
            agents.Clear();
            agentList.Clear();
            agentPool.Clear();
            BotTactics.ResetAll();
            count = search = trafficTick = 0;
            Array.Clear(columns, 0, columns.Length);
            int minNodes = columns.Length + 1;
            if (nodes == null || nodes.Length < minNodes) nodes = new Node[minNodes];
            else Array.Clear(nodes, 0, nodes.Length);
            float ceiling = 32f, floor = -4f;
            if (spawns != null)
                foreach (Vector3 p in spawns)
                {
                    ceiling = Mathf.Max(ceiling, p.y + 12f);
                    floor = Mathf.Min(floor, p.y - 4f);
                }

            Physics.SyncTransforms();
            if (bakeHits == null) bakeHits = new RaycastHit[16];
            var hits = bakeHits;
            for (int cell = 0; cell < columns.Length; cell++)
            {
                var origin = new Vector3(MinX + (cell % Width + 0.5f) * Pitch, ceiling,
                                         MinZ + (cell / Width + 0.5f) * Pitch);
                int n;
                while ((n = Physics.RaycastNonAlloc(origin, Vector3.down, hits,
                            ceiling - floor, Mask, Ignore)) == hits.Length)
                {
                    Array.Resize(ref hits, hits.Length * 2);
                    bakeHits = hits;
                }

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
            EnsureIntBuffer(ref links, size * 8);
            EnsureIntBuffer(ref stamp, size);
            EnsureIntBuffer(ref parent, size);
            EnsureIntBuffer(ref heap, size);
            EnsureIntBuffer(ref slot, size);
            EnsureIntBuffer(ref trafficStamp, size);
            EnsureFloatBuffer(ref cost, size);
            EnsureFloatBuffer(ref priority, size);
            EnsureFloatBuffer(ref trafficPenalty, size);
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

        void MarkTraffic(Agent self, float now)
        {
            if (++trafficTick == int.MaxValue)
            {
                Array.Clear(trafficStamp, 0, trafficStamp.Length);
                trafficTick = 1;
            }
            for (int k = 0; k < agentList.Count; k++)
            {
                Agent other = agentList[k];
                if (other == self || now - other.seen > 0.25f) continue;
                int occupied = other.lastNode;
                if (occupied > 0 && occupied < trafficStamp.Length) AddTrafficPenalty(occupied, 0.80f);
                if (other.cursor < 0) continue;
                int stop = Mathf.Max(0, other.cursor - 6);
                for (int idx = other.cursor; idx >= stop; idx--)
                {
                    int wp = other.path[idx];
                    if (wp <= 0 || wp >= trafficStamp.Length) continue;
                    float weight = 0.42f - (other.cursor - idx) * 0.045f;
                    AddTrafficPenalty(wp, Mathf.Max(0.14f, weight));
                }
            }
        }

        void AddTrafficPenalty(int node, float penalty)
        {
            if (trafficStamp[node] != trafficTick)
            {
                trafficStamp[node] = trafficTick;
                trafficPenalty[node] = penalty;
            }
            else if (penalty > trafficPenalty[node])
            {
                trafficPenalty[node] = penalty;
            }
        }

        void FindPath(Agent a, int start, float now)
        {
            if (++search == int.MaxValue)
            {
                Array.Clear(stamp, 0, stamp.Length);
                search = 1;
            }
            MarkTraffic(a, now);
            Vector3 startPos = nodes[start].point;
            Vector3 goalPos = nodes[a.destination].point;
            int maxPath = a.path.Length - 1;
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
                    while (i != start && a.cursor < maxPath)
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
                    float extra = BotTactics.LaneBias(a.id, nodes[j].point, startPos, goalPos);
                    if (trafficStamp[j] == trafficTick) extra += trafficPenalty[j];
                    if (a.stuck.IsNodeBlocked(j, now)) extra += 3.5f;
                    float next = cost[i] + (d < 4 ? 1f : Diagonal) + nodes[j].penalty + extra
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

        bool Pull(Agent a, int start, Vector3 feet, float now)
        {
            // Bound work at a tight corner, even if the remainder of the route is long.
            for (int k = Mathf.Max(0, a.cursor - 18); k <= a.cursor; k++)
            {
                int node = a.path[k];
                if (a.stuck.IsNodeBlocked(node, now)) continue;
                if (!Visible(start, feet, node, Waypoint(a, k))) continue;
                a.cursor = k;
                return true;
            }
            return false;
        }

        void Plan(Agent a, int start, Vector3 feet, float now)
        {
            if (!a.stuck.IsNodeBlocked(a.destination, now) &&
                Visible(start, feet, a.destination, a.endpoint))
            {
                a.path[0] = a.destination;
                a.cursor = 0;
                return;
            }
            FindPath(a, start, now);
            if (a.cursor >= 0) Pull(a, start, feet, now);
        }

        Vector3 Separate(Agent a, int start, Vector3 feet, Vector3 forward, float now)
        {
            Vector3 right = new Vector3(forward.z, 0f, -forward.x);
            float preferredSide = BotTactics.LaneSign(a.id) >= 0f ? 1f : -1f;
            float shift = 0f;
            for (int idx = 0; idx < agentList.Count; idx++)
            {
                Agent b = agentList[idx];
                if (a == b || now - b.seen > 0.2f || Mathf.Abs(b.last.y - feet.y) > 1.2f) continue;
                Vector3 offset = Flat(b.last - feet);
                float d2 = offset.sqrMagnitude;
                if (d2 < 0.0001f || d2 > 2.56f || Vector3.Dot(offset, forward) < -0.10f) continue;
                float side = Vector3.Dot(offset, right);
                if (Mathf.Abs(side) > 1.05f) continue;
                // 前方近乎共线时按槽位分翼避让，减少多机直线排队冲锋。
                float push = Mathf.Abs(side) > 0.08f ? (side > 0f ? -1f : 1f) : preferredSide;
                shift += push * (2.56f - d2) * 1.15f;
            }
            if (Mathf.Abs(shift) < 0.02f) return forward;
            Vector3 steer = BotTactics.SafeFlatNormalized(forward + right * Mathf.Clamp(shift, -2f, 2f), forward);
            return Trace(start, feet, feet + steer * 0.48f, 0) ? steer : forward;
        }

        Vector3 Escape(Agent a, int start, Vector3 feet, Vector3 desired, Vector3 escapeDir, float now)
        {
            Vector3 best = feet;
            float score = float.NegativeInfinity;
            // 优先评估 1 跳和 2 跳可达节点，便于从门洞/箱角脱出而不是原地反复横跳。
            for (int d = 0; d < 8; d++)
            {
                int j = links[start * 8 + d];
                if (j == 0) continue;
                TryEscapeCandidate(a, start, j, feet, desired, escapeDir, now, ref best, ref score);
                int jOffset = j * 8;
                for (int d2 = 0; d2 < 4; d2++)
                {
                    int k = links[jOffset + d2];
                    if (k == 0 || k == start || k == j) continue;
                    TryEscapeCandidate(a, start, k, feet, desired, escapeDir, now, ref best, ref score);
                }
            }
            return best;
        }

        void TryEscapeCandidate(Agent a, int start, int candidate, Vector3 feet,
                                Vector3 desired, Vector3 escapeDir, float now,
                                ref Vector3 best, ref float bestScore)
        {
            Vector3 offset = Flat(nodes[candidate].point - feet);
            if (offset.sqrMagnitude < 0.04f) return;
            float s = BotTactics.ScoreEscapeCandidate(
                offset, desired, escapeDir, nodes[candidate].penalty,
                a.stuck.IsNodeBlocked(candidate, now));
            if (s <= bestScore || !Visible(start, feet, candidate, nodes[candidate].point)) return;
            bestScore = s;
            best = nodes[candidate].point;
        }

        public Vector3 Steer(int id, Vector3 feet, Vector3 goal)
        {
            if (count == 0 || !BotTactics.IsFinite(feet) || !BotTactics.IsFinite(goal)) return Vector3.zero;
            int start = Nearest(feet, 0);
            if (start == 0) return Vector3.zero;
            if (!agents.TryGetValue(id, out Agent a))
            {
                a = agentPool.Count > 0 ? agentPool.Pop() : new Agent(count + 1);
                a.id = id;
                a.lastNode = start;
                a.region = 0;
                a.cursor = -1;
                a.destination = 0;
                a.requested = Vector3.zero;
                a.endpoint = Vector3.zero;
                a.last = feet;
                a.seen = 0f;
                a.retryAt = 0f;
                a.pullAt = 0f;
                a.escape = feet;
                a.stuck = default;
                agents.Add(id, a);
                agentList.Add(a);
            }

            float now = Time.time;
            int region = nodes[start].region;
            bool reset = region != a.region || now - a.seen > 0.6f || (feet - a.last).sqrMagnitude > 4f;
            a.last = feet;
            a.lastNode = start;
            a.seen = now;
            if (reset)
            {
                a.region = region;
                a.cursor = -1;
                a.stuck.Reset(feet, now);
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
                a.stuck.NotifyArrived(feet, now);
                return Vector3.zero;
            }

            if (now < a.stuck.escapeUntil)
            {
                Vector3 outwards = BotTactics.SafeFlatNormalized(a.escape - feet, Vector3.zero);
                if (outwards.sqrMagnitude > 0.01f) return outwards;
                a.stuck.escapeUntil = 0f;
            }

            if (replan || now >= a.pullAt ||
                (a.cursor > 0 && Flat(Waypoint(a, a.cursor) - feet).sqrMagnitude < 0.0625f))
            {
                if (replan || !Pull(a, start, feet, now)) Plan(a, start, feet, now);
                a.pullAt = now + 0.09f;
            }
            if (a.cursor < 0) return Vector3.zero;

            int currentNode = a.path[a.cursor];
            Vector3 delta = Flat(Waypoint(a, a.cursor) - feet);
            Vector3 dir = BotTactics.SafeFlatNormalized(delta, goal - feet);
            if (a.stuck.Evaluate(id, feet, dir, currentNode, now, out Vector3 escapeBias))
            {
                a.escape = Escape(a, start, feet, dir, escapeBias, now);
                a.cursor = -1;
                Vector3 escDir = BotTactics.SafeFlatNormalized(a.escape - feet, Vector3.zero);
                if (escDir.sqrMagnitude > 0.01f) return escDir;
                a.stuck.escapeUntil = 0f;
                return Vector3.zero;
            }

            dir = Separate(a, start, feet, dir, now);
            float distance = Mathf.Min(0.45f, delta.magnitude);
            // At a ramp crest a horizontal probe would hit the side of the landing.
            Vector3 sweep = dir;
            sweep.y = Mathf.Max(0f, (dir.x * nodes[start].riseX + dir.z * nodes[start].riseZ) / Pitch);
            if (distance > 0.01f && sweep.sqrMagnitude > 0.0001f &&
                Wall(feet, sweep.normalized, distance * sweep.magnitude, out RaycastHit hit))
            {
                Vector3 normal = BotTactics.SafeFlatNormalized(hit.normal, -dir);
                Vector3 slide = dir - normal * Vector3.Dot(dir, normal);
                a.pullAt = 0f;
                if (slide.sqrMagnitude > 0.025f)
                {
                    slide = BotTactics.SafeFlatNormalized(slide.normalized + normal * 0.12f, dir);
                    if (slide.sqrMagnitude > 0.01f && Trace(start, feet, feet + slide * distance, 0)) return slide;
                }
                Vector3 recenter = BotTactics.SafeFlatNormalized(nodes[start].point - feet, Vector3.zero);
                if (recenter.sqrMagnitude > 0.01f) return recenter;
                Vector3 sideEscape = Escape(a, start, feet, dir, normal, now);
                return BotTactics.SafeFlatNormalized(sideEscape - feet, Vector3.zero);
            }
            return dir;
        }

        public void Forget(int id)
        {
            if (agents.TryGetValue(id, out Agent a))
            {
                agents.Remove(id);
                agentList.Remove(a);
                agentPool.Push(a);
            }
            BotTactics.Forget(id);
        }
    }
}
