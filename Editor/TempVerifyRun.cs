#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

public static class TempVerifyRun
{
    private static string Dir => Path.Combine(Path.GetTempPath(), "newmap-verify");

    [InitializeOnLoadMethod]
    private static void Arm() => EditorApplication.delayCall += () =>
    {
        string marker = Path.Combine(Dir, "run.txt");
        if (!File.Exists(marker) || EditorApplication.isPlayingOrWillChangePlaymode) return;
        string[] groups = File.ReadAllLines(marker);
        File.Delete(marker);
        var api = ScriptableObject.CreateInstance<TestRunnerApi>();
        api.RegisterCallbacks(new Report());
        api.Execute(new ExecutionSettings(new Filter { testMode = TestMode.EditMode, groupNames = groups }));
    };

    private sealed class Report : ICallbacks
    {
        public void RunStarted(ITestAdaptor tests) => File.WriteAllText(Path.Combine(Dir, "started.txt"), tests.TestCaseCount.ToString());
        public void TestStarted(ITestAdaptor test) { }
        public void TestFinished(ITestResultAdaptor result) { }
        public void RunFinished(ITestResultAdaptor result)
        {
            var text = new StringBuilder($"PASS {result.PassCount} FAIL {result.FailCount} SKIP {result.SkipCount}\n");
            Walk(result, text);
            File.WriteAllText(Path.Combine(Dir, "result.txt"), text.ToString());
        }
        private static void Walk(ITestResultAdaptor result, StringBuilder text)
        {
            if (result.HasChildren) { foreach (var child in result.Children) Walk(child, text); return; }
            if (result.TestStatus == TestStatus.Failed) text.AppendLine($"FAILED {result.FullName}\n{result.Message}\n{result.StackTrace}\n");
        }
    }
}
#endif