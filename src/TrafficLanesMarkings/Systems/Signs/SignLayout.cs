using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>One row of a way on a sign: a highway's shield, a name, or both.</summary>
    internal struct SignRow
    {
        public string shield;
        public string text;
    }

    /// <summary>A road that traffic can take at a junction, as a sign shows it.</summary>
    internal sealed class SignWay
    {
        public Entity edge;
        /// <summary>The first and the last lane that leads there, counted from the left.</summary>
        public int first = int.MaxValue;
        public int last = -1;
        public int lanes;
        /// <summary>Radians to the right of the way traffic arrives.</summary>
        public float angle;
        public bool isHighway;
        /// <summary>It turns off the highway.</summary>
        public bool isExit;
        /// <summary>Every lane that leads there leads nowhere else.</summary>
        public bool isOnlyWay = true;
        /// <summary>The number of the exit, or 0.</summary>
        public int number;
        /// <summary>What the sign shows as that number; null for none.</summary>
        public string shownNumber;
        public readonly List<SignRow> rows = new List<SignRow>();
    }

    /// <summary>What a sign stands on. Metres to the right of the sign's middle and above it: for one
    /// over the road that is the middle of the road, for one on posts of its own the ground beside
    /// it.</summary>
    internal struct SignStand
    {
        /// <summary>1 where the post of a sign with one stands on the right, -1 on the left.</summary>
        public float side;
        /// <summary>A post on each side and the sign between them.</summary>
        public bool isGantry;
        /// <summary>Where the posts stand.</summary>
        public float postLeft;
        public float postRight;
        public float footLeft;
        public float footRight;
        /// <summary>How far boards may reach.</summary>
        public float left;
        public float right;
        /// <summary>On a bridge: there is no ground beside the road, so every sign hangs from an
        /// arm.</summary>
        public bool isRaised;
    }

    /// <summary>
    /// Arranges what a sign says on its boards and builds its posts and beams around them. Sizes:
    /// boards over the road 5.7 m above it, posts, beams and braces as in Smart Road Signs; plates with
    /// street names as in Maestro Dynamic Street Sign. Main thread only.
    /// </summary>
    internal sealed class SignLayout
    {
        private const float kOverRoad = 5.7f;
        private const float kBesideRoad = 2.1f;
        private const float kAtExit = 1.5f;
        private const float kThickness = 0.09f;
        private const float kCapital = 0.36f;
        private const float kSmallCapital = 0.27f;
        // From one row to the next.
        private const float kRow = 0.58f;
        private const float kMargin = 0.3f;
        private const float kBorder = 0.05f;
        private const float kCorner = 0.15f;
        private const float kGap = 0.3f;
        private const float kHalfLane = 1.8f;
        private const float kNarrowest = 2.4f;
        // The widest board beside the road.
        private const float kWidest = 7.8f;
        // The widest shield of a highway, and the widest field for an exit's number.
        private const float kWidestNumber = 1.6f;
        private const float kArrowWidth = 0.6f;
        private const float kArrowHeight = 0.8f;
        // The lower part of a board over the road, for the arrows.
        private const float kArrowBand = 1.1f;
        // The steel, behind the boards.
        private const float kSteel = -0.17f;

        private readonly SignLetters _letters;
        private readonly List<float> _bounds = new List<float>();

        /// <summary>Set before each round of signs.</summary>
        public SignStyle Style = SignStyle.American;

        public SignLayout(SignLetters letters) => _letters = letters;

        // ----- over the road ----------------------------------------------------------

        /// <summary>Boards side by side over the lanes, one for each way, with an arrow for every
        /// lane.</summary>
        /// <param name="ways">From left to right.</param>
        /// <param name="lanes">Where the lanes are, metres to the right of the middle of the
        /// road.</param>
        public void Overhead(RoadSign sign, List<SignWay> ways, List<float> lanes, in SignStand stand)
        {
            int rows = 1;
            for (int i = 0; i < ways.Count; i++) rows = math.max(rows, ways[i].rows.Count);
            float height = kArrowBand + rows * kRow + kMargin * 0.5f;
            FindBounds(ways, lanes, stand);
            float left = float.MaxValue, right = float.MinValue;
            for (int i = 0; i < ways.Count; i++)
            {
                SignWay way = ways[i];
                float from = _bounds[i] + (i == 0 ? 0f : kGap * 0.5f), to = _bounds[i + 1] - (i == ways.Count - 1 ? 0f : kGap * 0.5f);
                float firstArrow = math.clamp(lanes[way.first], from + kArrowWidth, to - kArrowWidth);
                float lastArrow = math.clamp(lanes[way.last], from + kArrowWidth, to - kArrowWidth);
                float width = math.min(math.max(WidthOf(way), lastArrow - firstArrow + 2f * kArrowWidth), to - from);
                float middle = math.clamp((firstArrow + lastArrow) * 0.5f, from + width * 0.5f, to - width * 0.5f);
                float corner = middle - width * 0.5f;
                SignBoard board = AddBoard(sign, corner, kOverRoad, new float2(width, height), Style.guide);
                // Fewer rows than on the other boards stand in the middle.
                float first = height - kMargin - kCapital - (rows - way.rows.Count) * kRow * 0.5f;
                for (int r = 0; r < way.rows.Count; r++) AddRow(board, way.rows[r], new float2(width * 0.5f, first - r * kRow), width - 2f * kMargin);
                AddArrows(board, way, lanes, corner);
                if (way.shownNumber != null) AddTab(sign, way, corner, width, kOverRoad + height);
                left = math.min(left, corner);
                right = math.max(right, corner + width);
            }
            AddSteel(sign, stand, left, right, kOverRoad, height);
        }

        /// <summary>Where one way ends and the next begins: between their lanes, in the middle of a
        /// lane that leads both ways. The outer boards may reach past the lanes for a long
        /// name.</summary>
        private void FindBounds(List<SignWay> ways, List<float> lanes, in SignStand stand)
        {
            int last = ways.Count;
            _bounds.Clear();
            _bounds.Add(lanes[ways[0].first] - kHalfLane);
            for (int i = 1; i < last; i++) _bounds.Add(math.max((lanes[ways[i - 1].last] + lanes[ways[i].first]) * 0.5f, _bounds[i - 1] + kNarrowest));
            _bounds.Add(math.max(lanes[ways[last - 1].last] + kHalfLane, _bounds[last - 1] + kNarrowest));
            float missing = WidthOf(ways[last - 1]) + kGap - (_bounds[last] - _bounds[last - 1]);
            if (missing > 0f) _bounds[last] = math.max(_bounds[last], math.min(_bounds[last] + missing, stand.right));
            missing = WidthOf(ways[0]) + kGap - (_bounds[1] - _bounds[0]);
            if (missing > 0f) _bounds[0] = math.min(_bounds[0], math.max(_bounds[0] - missing, stand.left));
        }

        private void AddArrows(SignBoard board, SignWay way, List<float> lanes, float corner)
        {
            bool isOnly = way.isExit && way.isOnlyWay && Style.isAmerican;
            float middle = board.size.x * 0.5f;
            float height = kArrowBand * 0.5f;
            if (isOnly) board.shapes.Add(Box(new float2(middle, height), new float2(middle - kMargin * 0.5f, 0.38f), 0.06f, SignStyle.Yellow));
            float size = isOnly ? 0.75f : 1f;
            float angle = isOnly ? math.PI : ArrowOf(way, math.radians(Style.laneArrow));
            Color32 color = isOnly ? SignStyle.Black : SignStyle.White;
            float previous = float.MinValue;
            int count = 0;
            for (int lane = way.first; lane <= way.last; lane++)
            {
                if ((way.lanes & (1 << lane)) == 0) continue;
                float at = way.first == way.last ? middle : math.clamp(lanes[lane] - corner, kArrowWidth, board.size.x - kArrowWidth);
                // Two lanes of a board that is too narrow for them.
                if (at - previous < kArrowWidth) continue;
                previous = at;
                count++;
                AddArrow(board, new float2(at, height), new float2(kArrowWidth, kArrowHeight) * size, angle, color);
            }
            if (!isOnly) return;
            float baseline = height - kSmallCapital * 0.5f;
            if (count > 1) AddText(board, "EXIT ONLY", new float2(middle, baseline), kSmallCapital, 2f, color);
            else
            {
                float half = (middle - kMargin * 0.5f - kArrowWidth * 0.5f) * 0.5f;
                AddText(board, "EXIT", new float2(middle - kArrowWidth * 0.5f - half, baseline), kSmallCapital, half * 1.7f, color);
                AddText(board, "ONLY", new float2(middle + kArrowWidth * 0.5f + half, baseline), kSmallCapital, half * 1.7f, color);
            }
        }

        /// <summary>The small board with the exit's number on top of an American one, on the side the
        /// exit is on.</summary>
        private void AddTab(RoadSign sign, SignWay way, float corner, float width, float bottom)
        {
            string text = Style.exitWord + " " + way.shownNumber;
            var size = new float2(math.min(_letters.Width(text, kSmallCapital) + 2f * kMargin, width), 0.52f);
            SignBoard board = AddBoard(sign, way.angle >= 0f ? corner + width - size.x : corner, bottom + 0.02f, size, Style.guide);
            AddText(board, text, new float2(size.x * 0.5f, (size.y - kSmallCapital) * 0.5f), kSmallCapital, size.x - kMargin, SignStyle.White);
        }

        private void AddSteel(RoadSign sign, in SignStand stand, float left, float right, float bottom, float height)
        {
            float low = bottom + height * 0.25f, high = bottom + height * 0.8f;
            float from, to;
            if (stand.isGantry)
            {
                from = stand.postLeft;
                to = stand.postRight;
                AddPost(sign, from, stand.footLeft, high + 0.12f, 0.24f);
                AddPost(sign, to, stand.footRight, high + 0.12f, 0.24f);
            }
            else
            {
                from = stand.side > 0f ? stand.postRight : stand.postLeft;
                to = stand.side > 0f ? math.min(left + kMargin, from - 1f) : math.max(right - kMargin, from + 1f);
                AddPost(sign, from, stand.side > 0f ? stand.footRight : stand.footLeft, high + 0.12f, 0.3f);
            }
            sign.AddBar(RoadSign.At(from, high, kSteel), RoadSign.At(to, high, kSteel), 0.16f);
            sign.AddBar(RoadSign.At(from, low, kSteel), RoadSign.At(to, low, kSteel), 0.14f);
            int braces = math.max(3, (int)math.round(math.abs(to - from) / 3.5f));
            for (int i = 0; i < braces; i++)
            {
                bool rises = (i & 1) == 0;
                sign.AddBar(RoadSign.At(math.lerp(from, to, i / (float)braces), rises ? low : high, kSteel),
                    RoadSign.At(math.lerp(from, to, (i + 1) / (float)braces), rises ? high : low, kSteel), 0.07f);
            }
        }

        private static void AddPost(RoadSign sign, float at, float foot, float top, float thickness)
        {
            sign.AddBar(RoadSign.At(at, foot, kSteel), RoadSign.At(at, top, kSteel), thickness);
            sign.AddBar(RoadSign.At(at, foot, kSteel), RoadSign.At(at, foot + 0.35f, kSteel), thickness * 3f);
        }

        // ----- beside the road --------------------------------------------------------

        /// <summary>One board with a row for each way: its arrow and its first name. For a highway
        /// that crosses others on the level.</summary>
        public void Ways(RoadSign sign, List<SignWay> ways, in SignStand stand)
        {
            const float kWayRow = 0.95f;
            float names = 0f;
            for (int i = 0; i < ways.Count; i++) names = math.max(names, WidthOf(ways[i].rows[0]));
            float arrow = kArrowHeight + kMargin;
            var size = new float2(math.clamp(names + arrow + 2f * kMargin, 3f, kWidest), ways.Count * kWayRow + kMargin);
            SignBoard board = AddStanding(sign, size, kBesideRoad, stand);
            for (int i = 0; i < ways.Count; i++)
            {
                float middle = size.y - kMargin * 0.5f - (i + 0.5f) * kWayRow;
                // The arrow on the side it points to.
                bool onRight = ways[i].isExit && ways[i].angle > 0f;
                AddArrow(board, new float2(onRight ? size.x - kMargin - kArrowHeight * 0.5f : kMargin + kArrowHeight * 0.5f, middle),
                    new float2(kArrowWidth, kArrowHeight), ArrowOf(ways[i], 0f), SignStyle.White);
                float room = size.x - arrow - 2f * kMargin;
                AddRow(board, ways[i].rows[0], new float2(onRight ? kMargin + room * 0.5f : size.x - kMargin - room * 0.5f, middle - kCapital * 0.5f), room);
            }
        }

        /// <summary>Where an exit leads and how far it is.</summary>
        public void Advance(RoadSign sign, SignWay exit, string distance, in SignStand stand)
        {
            string number = exit.shownNumber;
            // In Europe the number stands on the board, before the distance.
            var last = new SignRow { text = distance };
            float chip = !Style.isAmerican && number != null ? math.min(_letters.Width(number, kSmallCapital) + kMargin * 1.5f, kWidestNumber) : 0f;
            float width = math.max(WidthOf(exit), chip + _letters.Width(distance, kCapital) + 3f * kMargin);
            var size = new float2(math.clamp(width, 3f, kWidest), (exit.rows.Count + 1) * kRow + kMargin * 1.2f);
            SignBoard board = AddStanding(sign, size, kBesideRoad, stand);
            float baseline = size.y - kMargin - kCapital;
            for (int i = 0; i < exit.rows.Count; i++) AddRow(board, exit.rows[i], new float2(size.x * 0.5f, baseline - i * kRow), size.x - 2f * kMargin);
            baseline -= exit.rows.Count * kRow;
            AddRow(board, last, new float2(size.x * 0.5f + chip * 0.5f, baseline), size.x - 2f * kMargin - chip);
            if (chip > 0f)
            {
                var middle = new float2(kMargin + chip * 0.5f, baseline + kCapital * 0.5f);
                board.shapes.Add(Box(middle, new float2(chip * 0.5f, 0.24f), 0.08f, SignStyle.White));
                board.shapes.Add(Box(middle, new float2(chip * 0.5f - 0.04f, 0.2f), 0.05f, Style.guide));
                AddText(board, number, new float2(middle.x, middle.y - kSmallCapital * 0.5f), kSmallCapital, chip - 0.1f, SignStyle.White);
            }
            // x points to the left.
            if (Style.isAmerican && number != null) AddTab(sign, exit, -board.corner.x, size.x, board.corner.y + size.y);
        }

        /// <summary>The sign at the exit itself: the word, the number, and an arrow.</summary>
        public void Exit(RoadSign sign, SignWay exit, string word, string number, in SignStand stand)
        {
            bool toLeft = exit.angle < 0f;
            float angle = ArrowOf(exit, 0f);
            if (Style.isAmerican)
            {
                var size = new float2(math.clamp(_letters.Width(word, kCapital) + 2f * kMargin, 1.7f, 3f), 1.6f);
                SignBoard board = AddStanding(sign, size, kAtExit, stand, posts: 1);
                AddText(board, word, new float2(size.x * 0.5f, size.y - kMargin - kCapital), kCapital, size.x - kMargin, SignStyle.White);
                float side = number == null ? 0.5f : toLeft ? 0.28f : 0.72f;
                AddArrow(board, new float2(size.x * side, 0.5f), new float2(0.5f, 0.66f), angle, SignStyle.White);
                if (number != null) AddText(board, number, new float2(size.x * (1f - side), 0.5f - kCapital * 0.5f), kCapital, size.x * 0.44f, SignStyle.White);
            }
            else
            {
                string text = number == null ? word : word + " " + number;
                float name = math.min(_letters.Width(text, kCapital), 3.2f);
                var size = new float2(name + kArrowHeight + 3f * kMargin, 1.05f);
                SignBoard board = AddStanding(sign, size, kAtExit, stand, posts: 1);
                float arrow = kMargin + kArrowHeight * 0.5f;
                AddArrow(board, new float2(toLeft ? arrow : size.x - arrow, size.y * 0.5f), new float2(0.5f, 0.7f), angle, SignStyle.White);
                AddText(board, text, new float2(toLeft ? size.x - kMargin - name * 0.5f : kMargin + name * 0.5f, (size.y - kCapital) * 0.5f), kCapital, name, SignStyle.White);
            }
        }

        /// <summary>A board on posts of its own, or on an arm over the outer lanes where there is no
        /// ground beside the road.</summary>
        private SignBoard AddStanding(RoadSign sign, float2 size, float bottom, in SignStand stand, int posts = 2)
        {
            if (stand.isRaised)
            {
                float outer = stand.side > 0f ? stand.postRight - 0.1f : stand.postLeft + 0.1f;
                float corner = stand.side > 0f ? outer - size.x : outer;
                SignBoard hung = AddBoard(sign, corner, kOverRoad, size, Style.guide);
                AddSteel(sign, stand, corner, corner + size.x, kOverRoad, size.y);
                return hung;
            }
            SignBoard board = AddBoard(sign, -size.x * 0.5f, bottom, size, Style.guide);
            for (int i = 0; i < posts; i++)
            {
                float at = posts == 1 ? 0f : (i == 0 ? -0.38f : 0.38f) * size.x;
                sign.AddBar(RoadSign.At(at, -0.4f, -0.1f), RoadSign.At(at, bottom + size.y * 0.95f, -0.1f), 0.1f);
            }
            return board;
        }

        // ----- street names -----------------------------------------------------------

        /// <summary>A plate with a street's name, on both sides, that runs along the street from the
        /// post at the middle of the sign.</summary>
        /// <param name="along">In the world, as the sign of a street is not turned.</param>
        public void Plate(RoadSign sign, string name, float2 along, float bottom, float height)
        {
            float capital = height * 0.5f;
            float width = math.clamp(_letters.Width(name, capital) + height * 0.7f, height * 3f, height * 6.5f);
            var board = new SignBoard { right = new float3(along.x, 0f, along.y), size = new float2(width, height), thickness = 0.02f, twoSided = true };
            board.corner = board.right * 0.05f + new float3(0f, bottom, 0f) + board.Front * (board.thickness * 0.5f);
            sign.boards.Add(board);
            Frame(board, Style.plate, height * 0.05f, height * 0.12f);
            AddText(board, name, new float2(width * 0.5f, (height - capital) * 0.5f), capital, width - height * 0.5f, SignStyle.White);
        }

        // ----- parts --------------------------------------------------------------------

        private static SignBoard AddBoard(RoadSign sign, float left, float bottom, float2 size, Color32 ground)
        {
            var board = new SignBoard { corner = RoadSign.At(left, bottom, kThickness * 0.5f), right = RoadSign.At(1f, 0f, 0f), size = size, thickness = kThickness };
            sign.boards.Add(board);
            Frame(board, ground, kBorder, kCorner);
            return board;
        }

        /// <summary>The ground of a board, and a white line with round corners a little inside its
        /// edge.</summary>
        private static void Frame(SignBoard board, Color32 ground, float line, float radius)
        {
            float2 middle = board.size * 0.5f;
            board.shapes.Add(Box(middle, middle, 0f, ground));
            board.shapes.Add(Box(middle, middle - line, radius, SignStyle.White));
            board.shapes.Add(Box(middle, middle - 2f * line, math.max(radius - line, 0f), ground));
        }

        private static SignShape Box(float2 centre, float2 half, float radius, Color32 color)
            => new SignShape { kind = SignShapeKind.Box, centre = centre, half = half, radius = radius, color = color };

        private static void AddArrow(SignBoard board, float2 centre, float2 size, float angle, Color32 color)
            => board.shapes.Add(new SignShape { kind = SignShapeKind.Arrow, centre = centre, half = size * 0.5f, angle = angle, color = color });

        /// <summary>Straight on as given; an exit slantwise to its side, and a turn at a right angle
        /// straight to it.</summary>
        private static float ArrowOf(SignWay way, float straight)
        {
            if (!way.isExit) return straight;
            float turn = math.abs(way.angle) > math.PI / 3f ? math.PI * 0.5f : math.PI * 0.25f;
            return way.angle < 0f ? -turn : turn;
        }

        /// <summary>A text around a point on its baseline, smaller if it would be too wide.</summary>
        private void AddText(SignBoard board, string text, float2 at, float capital, float room, Color32 color)
        {
            float width = _letters.Width(text, capital);
            if (width <= 0f) return;
            float scale = math.min(1f, room / width);
            // Smaller letters stay in the middle of the row.
            board.texts.Add(new SignText { text = text, at = at + new float2(-width * scale * 0.5f, capital * (1f - scale) * 0.5f), capHeight = capital * scale, color = color });
        }

        private float ShieldWidth(string number) => math.min(_letters.Width(Style.routePrefix + number, kSmallCapital) + 0.36f, kWidestNumber);

        private float WidthOf(in SignRow row)
        {
            float width = row.text == null ? 0f : _letters.Width(row.text, kCapital);
            if (row.shield != null) width += ShieldWidth(row.shield) + (row.text == null ? 0f : kMargin * 0.7f);
            return width;
        }

        /// <summary>A board wide enough for the names of the way.</summary>
        private float WidthOf(SignWay way)
        {
            float width = 0f;
            for (int i = 0; i < way.rows.Count; i++) width = math.max(width, WidthOf(way.rows[i]));
            return math.max(width + 2f * kMargin, kNarrowest - kGap);
        }

        /// <summary>A row around a point on its baseline: the shield, then the name.</summary>
        private void AddRow(SignBoard board, in SignRow row, float2 at, float room)
        {
            float shield = row.shield == null ? 0f : ShieldWidth(row.shield);
            if (row.shield != null) room -= shield + kMargin * 0.7f;
            float name = row.text == null ? 0f : math.min(_letters.Width(row.text, kCapital), math.max(room, kCapital));
            float whole = shield + name + (row.shield != null && row.text != null ? kMargin * 0.7f : 0f);
            float left = at.x - whole * 0.5f;
            if (row.shield != null) AddShield(board, row.shield, new float2(left + shield * 0.5f, at.y + kCapital * 0.5f), shield);
            if (row.text != null) AddText(board, row.text, new float2(left + whole - name * 0.5f, at.y), kCapital, name, SignStyle.White);
        }

        /// <summary>The number of a highway: on blue with a red top in America, on blue in
        /// Europe.</summary>
        private void AddShield(SignBoard board, string number, float2 middle, float width)
        {
            const float kHalfHeight = 0.25f;
            const float kTop = 0.07f;
            var half = new float2(width * 0.5f, kHalfHeight);
            board.shapes.Add(Box(middle, half, 0.09f, SignStyle.White));
            board.shapes.Add(Box(middle, half - 0.03f, 0.06f, SignStyle.ShieldBlue));
            float2 text = middle;
            if (Style.isAmerican)
            {
                board.shapes.Add(Box(middle + new float2(0f, kHalfHeight - 0.03f - kTop * 0.5f), new float2(width * 0.5f - 0.06f, kTop * 0.5f), 0.02f, SignStyle.ShieldRed));
                text.y -= kTop * 0.5f;
            }
            AddText(board, Style.routePrefix + number, new float2(text.x, text.y - kSmallCapital * 0.5f), kSmallCapital, width - 0.14f, SignStyle.White);
        }
    }
}
