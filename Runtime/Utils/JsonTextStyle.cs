using System;
using System.Globalization;
using Cysharp.Text;

namespace HuliacDev.Utils
{
    /// <summary>
    /// JsonUtility.ToJson이 만든 들여쓴 JSON을 사람이 손으로 고치기 좋은 모양으로 다듬는 순수 유틸리티.
    /// 값의 순서와 구조는 바꾸지 않고 들여쓰기, 줄바꿈 문자, 소수 표기만 바꿈.
    /// </summary>
    internal static class JsonTextStyle
    {
        /// <summary>JsonUtility.ToJson(prettyPrint)이 한 단계마다 쓰는 공백 수.</summary>
        private const int SourceIndentWidth = 4;

        /// <summary>
        /// 표기가 이 글자 수 이상 짧아질 때만 float에서 온 값으로 봄. 소수 둘째 자리 값은 32768, 셋째 자리 값은 4096 미만이면 모두 여기에 들고,
        /// 그보다 크면 32768.03125처럼 긴 표기로 남는 값이 있음(읽으면 같은 값).
        /// </summary>
        private const int MinShortenedLength = 4;

        private const string DefaultIndent = "    ";

        /// <summary>
        /// 들여쓰기와 줄바꿈 문자(파일 끝 줄바꿈 포함)를 existingJson에 맞추고 소수를 짧게 적은 JSON을 돌려줌.
        /// 값 하나를 바꿔 저장했을 때 파일 전체가 바뀐 것으로 보이지 않고, 운영자가 적은 1.3이 1.2999999523162842로 바뀌지 않게 하기 위함임.
        /// 줄을 나누는 방식과 키 순서는 ToJson을 따르므로, 한 줄로 적은 객체는 여러 줄로 펼쳐짐.
        /// existingJson에 들여쓴 줄이 없으면(null 포함) 공백 4칸을, CRLF가 없으면 LF를 씀.
        /// </summary>
        public static string Apply(string json, string existingJson)
        {
            string indent = FindIndent(existingJson);
            string newLine = existingJson != null && existingJson.Contains("\r\n") ? "\r\n" : "\n";

            using (Utf16ValueStringBuilder builder = ZString.CreateStringBuilder())
            {
                int index = 0;
                while (index < json.Length)
                {
                    char current = json[index];
                    int start = index;

                    if (current == '"')
                    {
                        index = SkipString(json, index);
                        builder.Append(json, start, index - start);
                    }
                    else if (current == '-' || char.IsDigit(current))
                    {
                        while (index < json.Length && IsNumberChar(json[index])) index++;
                        builder.Append(ShortenNumber(json.Substring(start, index - start)));
                    }
                    else if (current == '\n')
                    {
                        // 문자열 안의 줄바꿈은 \n으로 이스케이프되어 있으므로, 실제 줄바꿈 뒤의 공백은 늘 들여쓰기임.
                        index++;
                        int spaceStart = index;
                        while (index < json.Length && json[index] == ' ') index++;

                        builder.Append(newLine);
                        int depth = (index - spaceStart) / SourceIndentWidth;
                        for (int i = 0; i < depth; i++) builder.Append(indent);
                    }
                    else
                    {
                        builder.Append(current);
                        index++;
                    }
                }

                if (existingJson != null && existingJson.EndsWith("\n", StringComparison.Ordinal)) builder.Append(newLine);

                return builder.ToString();
            }
        }

        /// <summary>
        /// 처음으로 들여쓴 줄의 앞 공백(공백 또는 탭)을 한 단계 들여쓰기로 보고 돌려줌. 그런 줄이 없으면 공백 4칸.
        /// </summary>
        private static string FindIndent(string existingJson)
        {
            if (existingJson == null) return DefaultIndent;

            int lineStart = 0;
            while (lineStart < existingJson.Length)
            {
                int index = lineStart;
                while (index < existingJson.Length && (existingJson[index] == ' ' || existingJson[index] == '\t')) index++;

                bool isBlankLine = index == existingJson.Length || existingJson[index] == '\r' || existingJson[index] == '\n';
                if (index > lineStart && !isBlankLine) return existingJson.Substring(lineStart, index - lineStart);

                int lineEnd = existingJson.IndexOf('\n', index);
                if (lineEnd < 0) break;

                lineStart = lineEnd + 1;
            }

            return DefaultIndent;
        }

        /// <summary>
        /// 여는 따옴표 위치에서 시작해 닫는 따옴표 바로 뒤 위치를 돌려줌. 이스케이프된 따옴표는 건너뜀.
        /// </summary>
        private static int SkipString(string json, int openQuoteIndex)
        {
            int index = openQuoteIndex + 1;
            while (index < json.Length && json[index] != '"')
            {
                index += json[index] == '\\' ? 2 : 1;
            }

            return Math.Min(index + 1, json.Length);
        }

        /// <summary>
        /// 숫자 표기에 쓰이는 글자인지 확인함.
        /// </summary>
        private static bool IsNumberChar(char value)
        {
            return char.IsDigit(value) || value == '.' || value == '-' || value == '+' || value == 'e' || value == 'E';
        }

        /// <summary>
        /// float에서 온 소수를 float로 다시 읽으면 같은 값이 되는 짧은 표기로 바꿈(1.2999999523162842 → 1.3).
        /// ToJson은 float을 double 자릿수로 적으므로, float로 바꿔도 값이 정확히 같고 표기가 크게 짧아지는 수만 float에서 온 것으로 봄.
        /// JSON만으로는 필드가 float인지 double인지 알 수 없어, 2097151.125처럼 float에도 담기는 double을 바꾸지 않으려고 길이까지 봄.
        /// 그래도 표기가 크게 짧아지는 double(1.3f를 넣은 경우 등)은 짧게 적혀, 다시 읽으면 float 정밀도 안에서 달라짐.
        /// 정수 값은 줄일 자릿수가 없고 큰 수(시각 등)가 바뀔 수 있어 손대지 않음.
        /// </summary>
        private static string ShortenNumber(string token)
        {
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return token;
            if (value == Math.Floor(value)) return token;

            float narrowed = (float)value;
            // 오차를 허용하는 비교가 아니라 float에 정확히 담기는지 확인하는 것이므로 ==로 비교함.
            if (narrowed != value) return token;

            string shortened = narrowed.ToString("R", CultureInfo.InvariantCulture);
            return token.Length - shortened.Length >= MinShortenedLength ? shortened : token;
        }
    }
}
