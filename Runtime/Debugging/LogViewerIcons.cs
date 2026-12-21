using UnityEngine;

namespace HuliacDev.Debugging
{
    /// <summary>로그 뷰어 아이콘. 흰색 그림이라 그릴 때 GUI.color로 색을 입힘.</summary>
    internal enum LogViewerIcon
    {
        Clear,
        Collapse,
        ClearOnLoad,
        Time,
        Scene,
        Memory,
        Fps,
        Graph,
        Search,
        Copy,
        Save,
        Info,
        Log,
        Warning,
        Error,
        Close,
        Back
    }

    /// <summary>
    /// 패키지 Resources(<c>HuliacDev/LogViewer/</c>)의 아이콘을 처음 쓸 때 불러와 둠.
    /// 그림은 <c>Runtime/Debugging/Icons~/make_icons.py</c> 로 만들었으며, 같은 이름의 64px 흰색 PNG로 바꿔 넣어도 됨.
    /// </summary>
    internal static class LogViewerIcons
    {
        private const string Folder = "HuliacDev/LogViewer/";

        private static readonly string[] Names =
        {
            "clear", "collapse", "clear_on_load", "time", "scene", "memory", "fps", "graph", "search", "copy", "save",
            "info", "log", "warning", "error", "close", "back"
        };

        private static readonly Texture2D[] Textures = new Texture2D[Names.Length];
        private static readonly bool[] Loaded = new bool[Names.Length];

        /// <summary>아이콘 텍스처. 파일이 없으면 null(아이콘 없이 그림).</summary>
        public static Texture2D Get(LogViewerIcon icon)
        {
            int index = (int)icon;
            if (!Loaded[index])
            {
                Textures[index] = Resources.Load<Texture2D>(Folder + Names[index]);
                Loaded[index] = true;
            }

            return Textures[index];
        }
    }
}
