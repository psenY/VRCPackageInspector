using System;
using UnityEditor;
using UnityEngine;

namespace PsenY7.PackageInspector.UI
{
    /// <summary>
    /// Manages preview Texture2D lifetime strictly on the Unity main thread.
    /// Guarantees immediate disposal on texture change, clear, domain reload, and dispose.
    /// </summary>
    public sealed class TexturePreviewController : IDisposable
    {
        private Texture2D _activeTexture;
        private string _activeKey = "";
        private bool _disposed;

        public Texture2D ActiveTexture => _activeTexture;
        public string ActiveKey => _activeKey;

        public TexturePreviewController()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
        }

        public void ShowPngBytes(string key, byte[] pngBytes)
        {
            if (_disposed) return;
            if (string.Equals(_activeKey, key, StringComparison.Ordinal) && _activeTexture != null)
            {
                return;
            }

            Clear();
            if (pngBytes == null || pngBytes.Length == 0)
            {
                return;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "PkgInspector_Preview"
            };

            if (tex.LoadImage(pngBytes, markNonReadable: true))
            {
                _activeTexture = tex;
                _activeKey = key ?? "";
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        public void Clear()
        {
            if (_activeTexture != null)
            {
                UnityEngine.Object.DestroyImmediate(_activeTexture);
                _activeTexture = null;
            }
            _activeKey = "";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AssemblyReloadEvents.beforeAssemblyReload -= Clear;
            Clear();
        }
    }
}
