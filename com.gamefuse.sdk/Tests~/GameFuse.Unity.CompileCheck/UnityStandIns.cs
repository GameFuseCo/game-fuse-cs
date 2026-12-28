// Stand-ins of the parts of the Unity API the GameFuse Runtime uses: same names and signatures as
// Unity 2022.3, empty bodies. Only for the compile check in this folder; never shipped (Tests~ is
// hidden from Unity).
using System;
using System.Collections;

namespace UnityEngine
{
    public class Object
    {
        public string name { get; set; }
        public HideFlags hideFlags { get; set; }
        public static void DontDestroyOnLoad(Object target) { }
        public static void Destroy(Object obj) { }
        public static implicit operator bool(Object exists) { return !ReferenceEquals(exists, null); }
        public static bool operator ==(Object x, Object y) { return ReferenceEquals(x, y); }
        public static bool operator !=(Object x, Object y) { return !ReferenceEquals(x, y); }
        public override bool Equals(object other) { return ReferenceEquals(this, other); }
        public override int GetHashCode() { return base.GetHashCode(); }
    }
    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject { return null; }
    }
    public class Component : Object { public GameObject gameObject { get { return null; } } }
    public class Behaviour : Component { public bool enabled { get; set; } }
    public class MonoBehaviour : Behaviour
    {
        public Coroutine StartCoroutine(IEnumerator routine) { return null; }
    }
    public class Coroutine { }
    public class YieldInstruction { }
    public class CustomYieldInstruction : IEnumerator
    {
        public virtual bool keepWaiting { get { return false; } }
        public object Current { get { return null; } }
        public bool MoveNext() { return keepWaiting; }
        public void Reset() { }
    }
    public class WaitForSecondsRealtime : CustomYieldInstruction { public WaitForSecondsRealtime(float time) { } }
    public class AsyncOperation : YieldInstruction
    {
        public bool isDone { get { return true; } }
        public float progress { get { return 1f; } }
        public event Action<AsyncOperation> completed { add { } remove { } }
    }
    public sealed class GameObject : Object
    {
        public GameObject() { }
        public GameObject(string name) { }
        public T AddComponent<T>() where T : Component { return null; }
        public T GetComponent<T>() { return default(T); }
        public static GameObject Find(string name) { return null; }
    }
    [Flags] public enum HideFlags { None = 0, HideInHierarchy = 1, HideInInspector = 2, DontSave = 52, HideAndDontSave = 61 }
    public enum LogType { Error, Assert, Warning, Log, Exception }
    public enum RuntimePlatform { OSXEditor, OSXPlayer, WindowsPlayer, WindowsEditor, IPhonePlayer, Android, LinuxPlayer, LinuxEditor, WebGLPlayer }
    public enum RuntimeInitializeLoadType { AfterSceneLoad, BeforeSceneLoad, AfterAssembliesLoaded, BeforeSplashScreen, SubsystemRegistration }
    [AttributeUsage(AttributeTargets.Method)] public class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute() { }
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) { }
    }
    [AttributeUsage(AttributeTargets.Field)] public class TooltipAttribute : Attribute { public TooltipAttribute(string tooltip) { } }
    [AttributeUsage(AttributeTargets.Field)] public class RangeAttribute : Attribute { public RangeAttribute(float min, float max) { } }
    [AttributeUsage(AttributeTargets.Field)] public class SerializeField : Attribute { }
    [AttributeUsage(AttributeTargets.Field)] public class HeaderAttribute : Attribute { public HeaderAttribute(string header) { } }
    [AttributeUsage(AttributeTargets.Class)] public class CreateAssetMenuAttribute : Attribute
    {
        public string fileName { get; set; }
        public string menuName { get; set; }
        public int order { get; set; }
    }
    [AttributeUsage(AttributeTargets.Class)] public class DisallowMultipleComponent : Attribute { }
    public static class Application
    {
        public delegate void LogCallback(string condition, string stackTrace, LogType type);
        public static event LogCallback logMessageReceived { add { } remove { } }
        public static event LogCallback logMessageReceivedThreaded { add { } remove { } }
        public static event Action quitting { add { } remove { } }
        public static bool isPlaying { get { return true; } }
        public static bool isEditor { get { return false; } }
        public static string persistentDataPath { get { return ""; } }
        public static string version { get { return ""; } }
        public static RuntimePlatform platform { get { return RuntimePlatform.OSXPlayer; } }
    }
    public static class SystemInfo
    {
        public static string operatingSystem { get { return ""; } }
        public static string deviceModel { get { return ""; } }
    }
    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
        public static void LogException(Exception exception) { }
    }
    public static class PlayerPrefs
    {
        public static bool HasKey(string key) { return false; }
        public static string GetString(string key) { return ""; }
        public static string GetString(string key, string defaultValue) { return defaultValue; }
        public static void SetString(string key, string value) { }
        public static void DeleteKey(string key) { }
        public static void Save() { }
    }
    public static class Resources
    {
        public static T Load<T>(string path) where T : Object { return null; }
    }
    public static class Time
    {
        public static float realtimeSinceStartup { get { return 0f; } }
        public static float unscaledTime { get { return 0f; } }
        public static float time { get { return 0f; } }
        public static float deltaTime { get { return 0f; } }
        public static float unscaledDeltaTime { get { return 0f; } }
    }
    // Unity 6: something to await that finishes on Unity's player loop.
    public class Awaitable
    {
        public static Awaitable WaitForSecondsAsync(float seconds, System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) { return new Awaitable(); }
        public Awaiter GetAwaiter() { return default(Awaiter); }
        public struct Awaiter : System.Runtime.CompilerServices.INotifyCompletion
        {
            public bool IsCompleted { get { return true; } }
            public void OnCompleted(Action continuation) { }
            public void GetResult() { }
        }
    }
    public static class JsonUtility
    {
        public static string ToJson(object obj) { return ""; }
        public static T FromJson<T>(string json) { return default(T); }
    }
}

namespace UnityEngine.SceneManagement
{
    public struct Scene { public string name { get { return ""; } } }
    public static class SceneManager
    {
        public static event UnityEngine.Events.UnityAction<Scene, Scene> activeSceneChanged { add { } remove { } }
        public static Scene GetActiveScene() { return default(Scene); }
    }
}

namespace UnityEngine.Events
{
    public delegate void UnityAction<T0, T1>(T0 arg0, T1 arg1);
}

namespace UnityEngine.Networking
{
    public class UnityWebRequestAsyncOperation : AsyncOperation
    {
        public UnityWebRequest webRequest { get { return null; } }
    }
    public class DownloadHandler : IDisposable
    {
        public string text { get { return ""; } }
        public byte[] data { get { return null; } }
        public void Dispose() { }
    }
    public sealed class DownloadHandlerBuffer : DownloadHandler { }
    public class UploadHandler : IDisposable
    {
        public string contentType { get; set; }
        public void Dispose() { }
    }
    public sealed class UploadHandlerRaw : UploadHandler { public UploadHandlerRaw(byte[] data) { } }
    public class UnityWebRequest : IDisposable
    {
        public const string kHttpVerbGET = "GET";
        public const string kHttpVerbPOST = "POST";
        public const string kHttpVerbPUT = "PUT";
        public const string kHttpVerbDELETE = "DELETE";
        public const string kHttpVerbPATCH = "PATCH";
        public enum Result { InProgress, Success, ConnectionError, ProtocolError, DataProcessingError }
        public UnityWebRequest() { }
        public UnityWebRequest(string url) { }
        public UnityWebRequest(string url, string method) { }
        public UnityWebRequest(string url, string method, DownloadHandler downloadHandler, UploadHandler uploadHandler) { }
        public string url { get; set; }
        public string method { get; set; }
        public int timeout { get; set; }
        public string error { get { return null; } }
        public long responseCode { get { return 0; } }
        public bool isDone { get { return true; } }
        public Result result { get { return Result.Success; } }
        public DownloadHandler downloadHandler { get; set; }
        public UploadHandler uploadHandler { get; set; }
        public void SetRequestHeader(string name, string value) { }
        public string GetResponseHeader(string name) { return null; }
        public UnityWebRequestAsyncOperation SendWebRequest() { return null; }
        public void Abort() { }
        public void Dispose() { }
        public static UnityWebRequest Get(string uri) { return null; }
        public static string EscapeURL(string s) { return s; }
    }
}
