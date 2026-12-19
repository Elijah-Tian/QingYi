using QingYi;
using System.Runtime.InteropServices;

internal static class SpeechChecks
{
    // 在本机合成中英文，验证实际 PCM 波形，测试不向扬声器播放音频。
    public static int Run()
    {
        foreach (var sample in new[] { ("branch", "英语"), ("树枝，分支。", "简体中文"), ("<branch> & <code>", "英语") })
        {
            dynamic audio = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream", true)!)!;
            try
            {
                using var voice = new Speech((object)audio);
                voice.Start(sample.Item1, sample.Item2);
                if (!SpinWait.SpinUntil(voice.Done, TimeSpan.FromSeconds(8)))
                    throw new Exception("语音合成超时");
                byte[] bytes = audio.GetData();
                if (bytes.Length < 1000 || bytes.All(b => b == 0)) throw new Exception("未生成有效语音");
                Console.WriteLine($"PASS {sample.Item2} {sample.Item1} {bytes.Length} bytes");
            }
            finally { Marshal.ReleaseComObject(audio); }
        }
        return 0;
    }
}
