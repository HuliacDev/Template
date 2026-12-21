using System;
using System.Globalization;
using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace HuliacDev.Editor
{
    /// <summary>
    /// 빌드 직전에 <c>Assets/StreamingAssets/build_info</c> 에 빌드한 컴퓨터와 시각("Build from &lt;컴퓨터&gt; at &lt;시각&gt;")을 씀.
    /// 로그 뷰어(LogViewer)의 정보 화면 Build 줄이 이 파일을 읽어, 현장 빌드가 언제 어느 컴퓨터에서 만들어졌는지 보여 줌.
    /// 빌드할 때마다 바뀌는 파일이므로 프로젝트의 .gitignore에서 <c>/Assets/StreamingAssets/build_info</c> 와 그 .meta를 뺌.
    /// </summary>
    internal sealed class BuildInfoWriter : IPreprocessBuildWithReport
    {
        // Runtime의 LogViewer.BuildInfoFileName과 같아야 함(Editor 어셈블리는 Runtime 어셈블리를 참조하지 않음).
        private const string FileName = "build_info";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            string folder = Path.Combine(Application.dataPath, "StreamingAssets");
            Directory.CreateDirectory(folder);
            string text = "Build from " + SystemInfo.deviceName + " at " +
                          DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(folder, FileName), text);
        }
    }
}
