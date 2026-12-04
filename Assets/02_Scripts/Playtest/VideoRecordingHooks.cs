using System;

namespace CaseFileOmission.Playtest
{
    /// <summary>
    /// F8 영상 자동 녹화 신호. 게임 코드는 시작·종료 신호만 보내고, 실제 녹화(Unity Recorder)는 에디터 전용 스크립트가 받아서 처리한다.
    /// 에디터가 아니거나 Recorder가 없으면 아무 일도 하지 않는다(빌드한 게임에는 영향이 없다).
    /// </summary>
    public static class VideoRecordingHooks
    {
        /// <summary>녹화 시작. 인자는 파일 이름에 쓸 영상 이름(예: "소개영상").</summary>
        public static Action<string> Start;
        public static Action Stop;
        public static Func<bool> IsRecording;

        public static void RequestStart(string videoName) => Start?.Invoke(videoName);
        public static void RequestStop() => Stop?.Invoke();
        public static bool Recording => IsRecording != null && IsRecording();
    }
}
