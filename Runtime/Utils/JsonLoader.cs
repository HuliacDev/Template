using System;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using ZLogger;

namespace HuliacDev.Utils
{
    /// <summary>
    /// JSON 파일 저장 및 로드 위치.
    /// </summary>
    public enum JsonStorageLocation
    {
        StreamingAssets,
        PersistentData
    }

    /// <summary>
    /// JSON 직렬화 및 파일 입출력을 담당하는 정적 유틸리티 클래스.
    /// 모든 데이터 파일 I/O 스트림의 최적화를 수행함.
    /// Android처럼 StreamingAssets가 URL인 플랫폼에서는 UnityWebRequest로 로드함.
    /// </summary>
    public static class JsonLoader
    {
        /// <summary>
        /// 저장할 때 내용을 먼저 쓰는 임시 파일의 접미사. 대상 파일 경로 뒤에 붙임.
        /// Unity는 확장자가 .tmp인 파일을 임포트하지 않으므로, 에디터의 StreamingAssets에 잠시 생겨도 .meta가 만들어지지 않음.
        /// </summary>
        internal const string TempFileSuffix = ".tmp";

        /// <summary>대상 파일 교체를 시도하는 최대 횟수. 백신·파일 감시가 잠깐 파일을 열고 있어 실패하는 경우를 넘기기 위함.</summary>
        private const int ReplaceAttemptCount = 3;

        /// <summary>교체에 실패했을 때 다시 시도하기 전에 기다리는 시간(밀리초).</summary>
        private const int ReplaceRetryDelayMilliseconds = 100;

        /// <summary>
        /// 지정된 저장 위치 기준 전체 경로를 생성함 (.json 확장자 자동 부착).
        /// </summary>
        private static string GetPath(string fileName, JsonStorageLocation location = JsonStorageLocation.StreamingAssets)
        {
            string fullFileName = fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? fileName : ZString.Concat(fileName, ".json");
            string basePath = location switch
            {
                JsonStorageLocation.PersistentData => Application.persistentDataPath,
                _ => Application.streamingAssetsPath
            };
            return Path.Combine(basePath, fullFileName).Replace("\\", "/");
        }

        /// <summary>
        /// 직접 파일 접근이 불가능한 URL 경로(Android APK 내부)인지 판별함.
        /// </summary>
        private static bool IsRemotePath(string path)
        {
            return path.Contains("://");
        }

        /// <summary>
        /// 로거가 있으면 ZLogger로, 없으면 Unity 콘솔로 경고를 남김.
        /// 정적 클래스라 로거를 주입받을 수 없으므로 호출자가 넘긴 로거를 사용함.
        /// </summary>
        private static void LogWarning(Microsoft.Extensions.Logging.ILogger logger, string message)
        {
            if (logger != null) logger.ZLogWarning($"{message}");
            else Debug.LogWarning(message);
        }

        /// <summary>
        /// 로거가 있으면 ZLogger로, 없으면 Unity 콘솔로 오류를 남김.
        /// </summary>
        private static void LogError(Microsoft.Extensions.Logging.ILogger logger, string message)
        {
            if (logger != null) logger.ZLogError($"{message}");
            else Debug.LogError(message);
        }

        /// <summary>
        /// StreamingAssets에서 JSON 파일을 비동기로 읽어오는 기본 오버로드.
        /// </summary>
        public static UniTask<T> LoadAsync<T>(string fileName, CancellationToken cancellationToken = default,
            Microsoft.Extensions.Logging.ILogger logger = null) where T : new()
            => LoadAsync<T>(fileName, JsonStorageLocation.StreamingAssets, cancellationToken, logger);

        /// <summary>
        /// 지정된 저장 위치에서 JSON 파일을 비동기적으로 읽어옴.
        /// 파일이 없거나 형식이 잘못되었으면 new T()를 반환하므로, 읽기 실패와 파일에 적힌 기본값을 구분해야 하면
        /// <see cref="TryLoadAsync{T}(string, JsonStorageLocation, CancellationToken, Microsoft.Extensions.Logging.ILogger)"/>를 쓸 것.
        /// 취소되면 기본값을 반환하지 않고 OperationCanceledException을 던짐.
        /// URL 기반 플랫폼(Android)에서는 UnityWebRequest, 그 외에는 파일 I/O를 사용함.
        /// logger를 넘기면 실패 로그를 ZLogger로 남기고, 없으면 Unity 콘솔로 대신 출력함.
        /// </summary>
        public static async UniTask<T> LoadAsync<T>(string fileName, JsonStorageLocation location,
            CancellationToken cancellationToken = default, Microsoft.Extensions.Logging.ILogger logger = null) where T : new()
        {
            (bool isSuccess, T data) result = await TryLoadAsync<T>(fileName, location, cancellationToken, logger);
            return result.data;
        }

        /// <summary>
        /// StreamingAssets에서 JSON 파일을 비동기로 읽어 성공 여부와 함께 반환하는 기본 오버로드.
        /// </summary>
        public static UniTask<(bool isSuccess, T data)> TryLoadAsync<T>(string fileName, CancellationToken cancellationToken = default,
            Microsoft.Extensions.Logging.ILogger logger = null) where T : new()
            => TryLoadAsync<T>(fileName, JsonStorageLocation.StreamingAssets, cancellationToken, logger);

        /// <summary>
        /// 지정된 저장 위치에서 JSON 파일을 비동기로 읽어 성공 여부와 함께 반환함.
        /// 파일이 없거나, 비어 있거나, 형식이 잘못되었거나(끝 쉼표 등), URL 요청이 실패하면 isSuccess가 false이고
        /// data는 null이 아닌 new T()임. 호출자는 isSuccess로 '읽기 실패'와 '파일에 false·0이 적혀 있음'을 구분해
        /// 실패했을 때 쓸 안전한 값을 직접 고를 수 있음. 실패 원인은 이 메서드가 로그로 남김.
        /// 취소되면 기본값을 반환하지 않고 OperationCanceledException을 던짐. 파괴된 호출부가 기본값으로
        /// 초기화를 이어가다 이미 해제된 객체에 접근하지 않게 하기 위함임.
        /// </summary>
        public static async UniTask<(bool isSuccess, T data)> TryLoadAsync<T>(string fileName, JsonStorageLocation location,
            CancellationToken cancellationToken = default, Microsoft.Extensions.Logging.ILogger logger = null) where T : new()
        {
            // 파일 없음처럼 await 없이 끝나는 실패 경로는 토큰을 확인하지 않아, 이미 취소된 호출부에도 기본값을 돌려줬음.
            // 어느 경로로 끝나든 취소가 먼저 전달되도록 시작할 때 확인함.
            cancellationToken.ThrowIfCancellationRequested();

            string path = GetPath(fileName, location);

            try
            {
                string json;

                if (IsRemotePath(path))
                {
                    json = await FetchViaWebRequestAsync(path, cancellationToken, logger);
                    if (json == null) return (false, new T());
                }
                else
                {
                    if (!File.Exists(path))
                    {
                        LogWarning(logger, ZString.Concat("[JsonLoader] JSON file not found: ", path));
                        return (false, new T());
                    }

                    json = await File.ReadAllTextAsync(path, cancellationToken);

                    await UniTask.SwitchToMainThread(cancellationToken);
                }

                // 내용이 "null"이거나 비어 있으면 FromJson이 예외 없이 null을 반환하므로 실패로 봄.
                T data = JsonUtility.FromJson<T>(json);
                if (data == null)
                {
                    LogWarning(logger, ZString.Concat("[JsonLoader] JSON file is empty: ", path));
                    return (false, new T());
                }

                return (true, data);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                LogError(logger, ZString.Concat("[JsonLoader] Failed to parse JSON async: ", path, ". Error: ", e.Message));
                return (false, new T());
            }
        }

        /// <summary>
        /// StreamingAssets에서 JSON 파일을 동기적으로 읽어오는 기본 오버로드.
        /// </summary>
        public static T Load<T>(string fileName) where T : new()
            => Load<T>(fileName, JsonStorageLocation.StreamingAssets);

        /// <summary>
        /// 지정된 저장 위치에서 JSON 파일을 동기적으로 읽어옴.
        /// Android처럼 직접 파일 접근이 불가능한 URL 기반 플랫폼에서는 동기 I/O 자체가
        /// 불가능하므로 지원하지 않으며, 호출 시 에러를 로그로 남기고 기본값을 반환함.
        /// 메인 스레드를 블로킹하므로 비동기 컨텍스트를 쓸 수 없는 초기화 극초반이나
        /// 에디터 전용 툴링 코드에서만 사용하고, 런타임 로직은 <see cref="LoadAsync{T}(string, JsonStorageLocation, CancellationToken, Microsoft.Extensions.Logging.ILogger)"/>를 쓸 것.
        /// </summary>
        public static T Load<T>(string fileName, JsonStorageLocation location) where T : new()
        {
            string path = GetPath(fileName, location);

            if (IsRemotePath(path))
            {
                Debug.LogError(ZString.Concat("[JsonLoader] Synchronous load is not supported for remote paths (Android): ", path));
                return new T();
            }

            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);

                    // 내용이 "null"이거나 비어 있으면 FromJson이 null을 반환하므로 폴백 처리함(비동기 TryLoadAsync와 같이 경고를 남김).
                    T data = JsonUtility.FromJson<T>(json);
                    if (data != null) return data;

                    Debug.LogWarning(ZString.Concat("[JsonLoader] JSON file is empty: ", path));
                    return new T();
                }

                Debug.LogWarning(ZString.Concat("[JsonLoader] JSON file not found: ", path));
            }
            catch (Exception e)
            {
                Debug.LogError(ZString.Concat("[JsonLoader] Failed to parse JSON: ", path, ". Error: ", e.Message));
            }

            return new T();
        }

        /// <summary>
        /// UnityWebRequest로 URL 경로의 JSON 문자열을 비동기로 받아옴. 요청이 실패하면 경고를 남기고 null을 반환함.
        /// </summary>
        private static async UniTask<string> FetchViaWebRequestAsync(string path, CancellationToken cancellationToken,
            Microsoft.Extensions.Logging.ILogger logger)
        {
            using (UnityWebRequest request = UnityWebRequest.Get(path))
            {
                try
                {
                    // ToUniTask는 result가 Success가 아니면 결과를 반환하는 대신
                    // UnityWebRequestException을 던지므로, 실패는 예외로 잡아 처리한다.
                    await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                }
                catch (UnityWebRequestException e)
                {
                    LogWarning(logger, ZString.Concat("[JsonLoader] Failed to fetch JSON: ", path, ". Error: ", e.Error));
                    return null;
                }

                return request.downloadHandler.text;
            }
        }

        /// <summary>
        /// 데이터를 StreamingAssets에 JSON으로 비동기 저장하는 기본 오버로드.
        /// </summary>
        public static UniTask<bool> SaveAsync<T>(string fileName, T data, CancellationToken cancellationToken = default,
            Microsoft.Extensions.Logging.ILogger logger = null)
            => SaveAsync<T>(fileName, data, JsonStorageLocation.StreamingAssets, cancellationToken, logger);

        /// <summary>
        /// 데이터를 JSON 형식으로 비동기 저장하고 성공 여부를 반환함 (.json 확장자 자동 부착).
        /// 임시 파일에 먼저 쓴 뒤 대상 파일과 바꾸므로, 저장 도중 전원이 꺼지거나 디스크가 가득 차도 기존 파일이 비거나 잘리지 않음.
        /// 쓰기에 실패하면(읽기 전용 위치, 권한 없음, 디스크 부족 등) 오류를 로그로 남기고 false를 반환함.
        /// 취소되면 기존 파일을 그대로 두고 OperationCanceledException을 던짐.
        /// 기존 파일이 있으면 들여쓰기와 줄바꿈 문자를 거기에 맞추고, float 값은 1.3처럼 짧게 적음(float로 읽으면 같은 값).
        /// StreamingAssets가 읽기 전용인 플랫폼(Android)에서는 저장할 수 없어 false를 반환함.
        /// logger를 넘기면 실패 로그를 ZLogger로 남기고, 없으면 Unity 콘솔로 대신 출력함.
        /// </summary>
        public static async UniTask<bool> SaveAsync<T>(string fileName, T data, JsonStorageLocation location,
            CancellationToken cancellationToken = default, Microsoft.Extensions.Logging.ILogger logger = null)
        {
            string path = GetPath(fileName, location);

            if (IsRemotePath(path))
            {
                LogError(logger, ZString.Concat("[JsonLoader] Saving to StreamingAssets is not supported on this platform: ", path));
                return false;
            }

            try
            {
                string rawJson = JsonUtility.ToJson(data, true);
                string json = await UniTask.RunOnThreadPool(() => MatchExistingStyle(path, rawJson, logger));
                await WriteAllTextAtomicallyAsync(path, json, cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                LogError(logger, ZString.Concat("[JsonLoader] Failed to save JSON async: ", path, ". Error: ", e.Message));
                return false;
            }
        }

        /// <summary>
        /// 데이터를 StreamingAssets에 JSON으로 동기 저장하는 기본 오버로드.
        /// </summary>
        public static bool Save<T>(string fileName, T data)
            => Save<T>(fileName, data, JsonStorageLocation.StreamingAssets);

        /// <summary>
        /// 데이터를 JSON 형식으로 동기적으로 저장하고 성공 여부를 반환함 (.json 확장자 자동 부착).
        /// 임시 파일을 거쳐 저장하는 방식, 실패 시 false를 반환하는 규칙, 기존 파일의 모양에 맞춰 적는 방식은 SaveAsync와 같음.
        /// StreamingAssets가 읽기 전용인 플랫폼(Android)에서는 저장할 수 없어 false를 반환함.
        /// 메인 스레드를 블로킹하므로 <see cref="SaveAsync{T}(string, T, JsonStorageLocation, CancellationToken, Microsoft.Extensions.Logging.ILogger)"/>를 쓸 수 없는 제한적인
        /// 상황(에디터 전용 툴링 등)에서만 사용할 것.
        /// </summary>
        public static bool Save<T>(string fileName, T data, JsonStorageLocation location)
        {
            string path = GetPath(fileName, location);

            if (IsRemotePath(path))
            {
                Debug.LogError(ZString.Concat("[JsonLoader] Saving to StreamingAssets is not supported on this platform: ", path));
                return false;
            }

            try
            {
                string json = MatchExistingStyle(path, JsonUtility.ToJson(data, true), null);
                WriteAllTextAtomically(path, json);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError(ZString.Concat("[JsonLoader] Failed to save JSON: ", path, ". Error: ", e.Message));
                return false;
            }
        }

        /// <summary>
        /// 저장할 JSON의 들여쓰기와 줄바꿈 문자를 지금 파일에 맞추고 소수를 짧게 적음. 파일이 없으면 ToJson의 들여쓰기를 씀.
        /// 파일을 읽지 못해도(다른 프로그램이 잠깐 잠금 등) 모양만 달라질 뿐이므로 경고를 남기고 저장은 이어 감.
        /// </summary>
        private static string MatchExistingStyle(string path, string json, Microsoft.Extensions.Logging.ILogger logger)
        {
            string existingJson = null;

            try
            {
                if (File.Exists(path)) existingJson = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                LogWarning(logger, ZString.Concat("[JsonLoader] Could not read the existing file to match its indentation: ", path, ". Error: ", e.Message));
            }

            return JsonTextStyle.Apply(json, existingJson);
        }

        /// <summary>
        /// 임시 파일에 내용을 비동기로 쓰고 디스크에 반영한 뒤 대상 파일과 바꿈. 실패하거나 취소되면 임시 파일을 지우고 예외를 다시 던짐.
        /// 대상 파일을 바로 덮어쓰면 쓰는 도중 끊겼을 때 파일이 비거나 잘린 채 남아, 다음 실행부터 기본값으로 읽히기 때문임.
        /// </summary>
        private static async UniTask WriteAllTextAtomicallyAsync(string path, string contents, CancellationToken cancellationToken)
        {
            string tempPath = PrepareTempPath(path);
            bool isWritten = false;

            try
            {
                // Encoding.UTF8.GetBytes는 BOM을 붙이지 않으므로 File.WriteAllText 기본값과 같은 BOM 없는 UTF-8이 됨.
                byte[] bytes = Encoding.UTF8.GetBytes(contents);
                // 디스크까지 비우는 Flush(true)가 프레임을 멈추지 않게 쓰기를 스레드 풀에서 함
                await UniTask.RunOnThreadPool(() =>
                {
                    using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        // OS 버퍼까지 비워 내용이 디스크에 기록된 뒤에 이름을 바꿈. 그렇지 않으면 전원이 끊겼을 때
                        // 이름 변경만 반영되고 내용은 비어 있는 파일이 남을 수 있음.
                        stream.Flush(true);
                    }
                }, cancellationToken: cancellationToken);

                isWritten = true;

                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        await UniTask.RunOnThreadPool(() => ReplaceWithTempFile(tempPath, path));
                        break;
                    }
                    catch (Exception e) when (IsTransientLock(e) && attempt < ReplaceAttemptCount)
                    {
                        await UniTask.Delay(ReplaceRetryDelayMilliseconds, DelayType.Realtime, cancellationToken: cancellationToken);
                    }
                }
            }
            catch
            {
                CleanUpFailedSave(tempPath, path, isWritten);
                throw;
            }
        }

        /// <summary>
        /// 임시 파일에 내용을 동기로 쓰고 디스크에 반영한 뒤 대상 파일과 바꿈. 실패하면 임시 파일을 지우고 예외를 다시 던짐.
        /// </summary>
        private static void WriteAllTextAtomically(string path, string contents)
        {
            string tempPath = PrepareTempPath(path);
            bool isWritten = false;

            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(contents);
                using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                isWritten = true;

                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        ReplaceWithTempFile(tempPath, path);
                        break;
                    }
                    catch (Exception e) when (IsTransientLock(e) && attempt < ReplaceAttemptCount)
                    {
                        Thread.Sleep(ReplaceRetryDelayMilliseconds);
                    }
                }
            }
            catch
            {
                CleanUpFailedSave(tempPath, path, isWritten);
                throw;
            }
        }

        /// <summary>
        /// 대상 파일을 다른 프로그램(백신, 파일 감시, 동기화 도구)이 잠깐 열고 있어 교체에 실패한 경우인지 확인함.
        /// 잠금은 공유 위반(IOException)이나 접근 거부(UnauthorizedAccessException)로 나타남. 파일이나 폴더가 없는 경우는
        /// 기다려도 풀리지 않으므로 재시도하지 않음.
        /// </summary>
        private static bool IsTransientLock(Exception e)
        {
            if (e is UnauthorizedAccessException) return true;
            return e is IOException && !(e is FileNotFoundException) && !(e is DirectoryNotFoundException);
        }

        /// <summary>
        /// 저장에 실패한 뒤 임시 파일을 정리함. 내용을 다 쓴 뒤 교체만 실패했는데 대상 파일이 없어졌으면(교체 도중 대상만
        /// 지워지는 Windows 오류 등) 새 내용까지 잃지 않도록 임시 파일을 대상 자리로 옮기고, 옮기지 못하면 지우지 않고 남김
        /// (다음 저장이 덮어씀). 그 밖의 경우는 임시 파일을 지움. 쓰는 도중 실패·취소한 임시 파일은 내용이 불완전하므로 옮기지 않음.
        /// </summary>
        private static void CleanUpFailedSave(string tempPath, string path, bool isWritten)
        {
            if (isWritten && !File.Exists(path) && File.Exists(tempPath))
            {
                try
                {
                    File.Move(tempPath, path);
                }
                catch (Exception)
                {
                    // 옮기지 못해도 임시 파일에 새 내용이 남아 있으므로 지우지 않음. 원래 예외는 호출부가 다시 던짐.
                }
                return;
            }

            DeleteTempFile(tempPath);
        }

        /// <summary>
        /// 대상 파일의 폴더가 없으면 만들고, 내용을 먼저 쓸 임시 파일 경로를 반환함.
        /// 임시 파일을 대상과 같은 폴더에 두어야 교체가 다른 볼륨으로의 복사 없이 이름 변경으로 끝남.
        /// </summary>
        private static string PrepareTempPath(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            return ZString.Concat(path, TempFileSuffix);
        }

        /// <summary>
        /// 다 쓴 임시 파일로 대상 파일을 바꿈. 대상이 있으면 File.Replace로 한 번에 교체하고, 없으면 이름만 바꿈.
        /// </summary>
        private static void ReplaceWithTempFile(string tempPath, string path)
        {
            if (File.Exists(path))
            {
                File.Replace(tempPath, path, null);
            }
            else
            {
                File.Move(tempPath, path);
            }
        }

        /// <summary>
        /// 실패한 저장의 임시 파일을 지움. 삭제 실패는 원래 예외를 덮지 않도록 무시하며, 남은 임시 파일은 다음 저장에서 덮어씀.
        /// </summary>
        private static void DeleteTempFile(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception)
            {
                // 호출부가 원래 예외를 다시 던져 저장 실패를 보고하므로 여기서는 추가로 처리하지 않음.
            }
        }
    }
}
