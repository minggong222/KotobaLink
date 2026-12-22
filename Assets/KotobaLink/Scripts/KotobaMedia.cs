using System;
using UnityEngine;

namespace KotobaLink
{
    public sealed class KotobaMedia : ScriptableObject
    {
        public Sprite[] Artwork;
        public TextAsset Dictionary;
        public TextAsset BeginnerWords;
        public TextAsset EverydayWords;
        public Font Font;
        public Font DisplayFont;
        public AudioClip Music;
        public AudioClip Tile;
        public AudioClip Move;

        public Sprite Sprite(string name) => Array.Find(Artwork, sprite => sprite.name == name);
    }
}
