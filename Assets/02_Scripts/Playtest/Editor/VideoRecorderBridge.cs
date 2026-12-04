using System;
using System.IO;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;

namespace CaseFileOmission.Playtest.Editor
{
    /// <summary>
    /// F8 영상의 녹화 신호(VideoRecordingHooks)를 받아 Unity Recorder로 게임 화면을 녹화한다.
    /// 1920×1080, 60fps 고정, H.264 MP4, 게임 소리 포함. 파일은 프로젝트 폴더 Recordings/에 영상 이름과 시각으로 저장한다.
    /// </summary>
    [InitializeOnLoad]
    internal static class VideoRecorderBridge
    {
        private const int Width = 1920, Height = 1080;
        private const float FrameRate = 60f;

        private static RecorderController _controller;

        static VideoRecorderBridge()
        {
            VideoRecordingHooks.Start = StartRecording;
            VideoRecordingHooks.Stop = StopRecording;
            VideoRecordingHooks.IsRecording = () => _controller != null && _controller.IsRecording();
            // 플레이 모드를 끝내면 녹화도 확실히 멈춰 파일이 깨지지 않게 한다.
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingPlayMode) StopRecording();
            };
        }

        private static void StartRecording(string videoName)
        {
            if (!EditorApplication.isPlaying) return;
            StopRecording();

            string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Recordings");
            Directory.CreateDirectory(folder);
            string fileName = $"{(string.IsNullOrWhiteSpace(videoName) ? "영상" : videoName)}_{DateTime.Now:yyyyMMdd_HHmmss}";

            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = fileName;
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High
            };
            movie.CaptureAudio = true;
            movie.ImageInputSettings = new GameViewInputSettings { OutputWidth = Width, OutputHeight = Height };
            movie.OutputFile = Path.Combine(folder, fileName); // 확장자는 Recorder가 붙인다.

            var settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRate = FrameRate;
            settings.CapFrameRate = true;

            _controller = new RecorderController(settings);
            _controller.PrepareRecording();
            if (_controller.StartRecording())
                Debug.Log($"[영상 녹화] 시작: {movie.OutputFile}.mp4 ({Width}×{Height}, {FrameRate}fps)");
            else
            {
                Debug.LogWarning("[영상 녹화] Recorder를 시작하지 못했습니다. Game 뷰가 열려 있는지 확인하세요.");
                _controller = null;
            }
        }

        private static void StopRecording()
        {
            if (_controller == null) return;
            if (_controller.IsRecording())
            {
                _controller.StopRecording();
                Debug.Log("[영상 녹화] 종료. 파일은 프로젝트 폴더의 Recordings/에 있습니다.");
            }
            _controller = null;
        }
    }
}
