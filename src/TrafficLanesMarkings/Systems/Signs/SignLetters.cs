using System.Collections.Generic;
using Game.Rendering;
using TMPro;
using Unity.Mathematics;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>One letter of a text, in heights of a capital letter from where the text begins on its
    /// baseline, and where its picture is in the font's.</summary>
    internal struct SignLetter
    {
        /// <summary>Left, bottom, right, top.</summary>
        public float4 place;
        public float4 uv;
        /// <summary>Index in <see cref="SignLetters.Pictures"/>.</summary>
        public int picture;
    }

    internal sealed class SignWord
    {
        public float width;
        public readonly List<SignLetter> letters = new List<SignLetter>();
    }

    /// <summary>A picture of letters of the font: how far each point is from the edge of a letter, half
    /// on the edge itself.</summary>
    internal struct LetterPicture
    {
        public Texture2D texture;
        /// <summary>The points of the picture between nothing and full.</summary>
        public float spread;
    }

    /// <summary>
    /// The lettering of the signs: the font the game writes the street names on the map with, which
    /// has every alphabet the game can be played in. The game's own text object lays a text out
    /// (OverlayRenderSystem.GetTextMesh, as AggregateMeshSystem uses it) and says which part of the
    /// font's picture each letter is. Main thread only.
    /// </summary>
    internal sealed class SignLetters
    {
        private const int kMaxWords = 4000;
        // The size the game sets its text object to before each use, and a line no name fills.
        private const float kFontSize = 200f;
        private const float kLineWidth = 10000f;
        // Of a font that does not say how high its capitals are.
        private const float kUsualCapital = 0.7f;
        // The text object counts in tenths.
        private const float kTextUnit = 0.1f;

        private readonly OverlayRenderSystem _overlay;
        private readonly Dictionary<string, SignWord> _words = new Dictionary<string, SignWord>();
        private readonly List<LetterPicture> _pictures = new List<LetterPicture>();
        private bool _warned;

        public SignLetters(OverlayRenderSystem overlay) => _overlay = overlay;

        public IReadOnlyList<LetterPicture> Pictures => _pictures;

        public float Width(string text, float capHeight) => Get(text).width * capHeight;

        public SignWord Get(string text)
        {
            if (_words.TryGetValue(text, out SignWord word)) return word;
            if (_words.Count >= kMaxWords) _words.Clear();
            word = LayOut(text);
            _words.Add(text, word);
            return word;
        }

        private SignWord LayOut(string text)
        {
            var word = new SignWord();
            if (string.IsNullOrWhiteSpace(text)) return word;
            TextMeshPro mesh = _overlay.GetTextMesh();
            // The game sets these three anew each time it uses the object.
            mesh.rectTransform.sizeDelta = new Vector2(kLineWidth, 100f);
            mesh.fontSize = kFontSize;
            mesh.alignment = TextAlignmentOptions.Center;
            TMP_TextInfo info = mesh.GetTextInfo(text);
            if (info == null || info.characterCount == 0) return word;

            var face = mesh.font.faceInfo;
            float capital = face.capLine > 0f ? face.capLine : face.pointSize * kUsualCapital;
            float unit = 1f / (capital * face.scale * kFontSize / face.pointSize * kTextUnit);
            TMP_CharacterInfo first = info.characterInfo[0], last = info.characterInfo[info.characterCount - 1];
            word.width = (last.xAdvance - first.origin) * unit;
            var origin = new float2(first.origin, first.baseLine);

            for (int i = 0; i < info.meshInfo.Length; i++)
            {
                TMP_MeshInfo part = info.meshInfo[i];
                if (part.vertexCount == 0 || part.material == null) continue;
                int picture = PictureOf(part.material);
                if (picture < 0) continue;
                // Four corners for each letter: lower left, upper left, upper right, lower right.
                for (int v = 0; v + 3 < part.vertexCount; v += 4)
                {
                    float2 min = (new float2(part.vertices[v].x, part.vertices[v].y) - origin) * unit;
                    float2 max = (new float2(part.vertices[v + 2].x, part.vertices[v + 2].y) - origin) * unit;
                    if (!math.all(max > min)) continue;
                    word.letters.Add(new SignLetter
                    {
                        place = new float4(min, max),
                        uv = new float4(part.uvs0[v].x, part.uvs0[v].y, part.uvs0[v + 2].x, part.uvs0[v + 2].y),
                        picture = picture,
                    });
                }
            }
            return word;
        }

        private int PictureOf(Material material)
        {
            var texture = material.mainTexture as Texture2D;
            if (texture == null || !texture.isReadable || texture.format != TextureFormat.Alpha8)
            {
                if (!_warned) Mod.log.Error("SignLetters: the picture of the game's font cannot be read, road signs have no text");
                _warned = true;
                return -1;
            }
            for (int i = 0; i < _pictures.Count; i++)
                if (_pictures[i].texture == texture) return i;
            // The font's own number for it, as its shader reads it.
            _pictures.Add(new LetterPicture { texture = texture, spread = 2f * material.GetFloat("_GradientScale") });
            return _pictures.Count - 1;
        }
    }
}
