using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using StudioXRCL.VirtualTour.External.SimpleSRT;
using StudioXRCL.VirtualTour.UI;
using StudioXRCL.VirtualTour.Utilities;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using XRAccess.Chirp;

namespace StudioXRCL.VirtualTour.Core
{
    /// <summary>
    /// Manages the lifecycle, playback and related audio/caption behavior for a virtual tour composed of 360 videos.
    /// </summary>
    public class TourManager : MonoBehaviour
    {
        /// <summary>
        /// Invoked when the active video index changes. Parameter is the new index.
        /// </summary>
        public Action<int> OnVideoChanged;

        /// <summary>
        /// Number of videos in the tour.
        /// </summary>
        public int VideoCount => videos.Count;

        /// <summary>
        /// Current active video index.
        /// </summary>
        public int CurrentVideoIndex => _currentIndex;
        
        [Header("References")]
        [Tooltip("Optional XR origin whose Y rotation will be set when switching videos.")]
        public GameObject xrOrigin;

        [Tooltip("Optional HMDRemovalDetector component. If assigned, the tour will automatically restart from the beginning when the headset is removed if 'restartTourOnHeadsetRemoved' is enabled.")]
        public HMDRemovalDetector hmdRemovalDetector;

        [Header("Video Tour Settings")]
        [Tooltip("Specify the folder within `Assets/StreamingAssets` where the video clips are located.")]
        public string videoFolderName = "Videos";

        [Tooltip("Filenames of the videos that comprise the tour.")]
        public List<VideoReference> videos = new();

        [Tooltip("Index of the video to start from (0 = first).")]
        public int startIndex = 0;

        [Tooltip("Once the last video ends, automatically go back to the starting video.")]
        public bool restartTourAfterLastVideo = false;

        [Tooltip("Restart the tour when the headset is removed.")]
        public bool restartTourOnHeadsetRemoved = true;

        [Tooltip("Auto-advance to the next video after the current one finishes.")]
        public bool autoAdvanceVideo = false;

        [Tooltip("Allow the video's audio to play through the device/headset.")]
        public bool enableBackgroundAudio = true;

        [Tooltip("What the XR Origin's Y rotation will be when switching to each video. Each video that has no override will default to 0.")]
        public List<float> defaultRotations = new();

        [Range(0f, 1f)]
        [Tooltip("Volume used for the video's background audio when enabled.")]
        public float backgroundAudioVolume = 0.25f;

        [Header("Commentary Audio Settings")]
        [Tooltip("Optional commentary audio objects for each supported language.")]
        public List<CommentaryAudio> commentaryAudio = new();

        [Tooltip("Allow commentary audio to play.")]
        public bool enableCommentaryAudio = true;
        [Tooltip("Language code (e.g., 'en', 'es') of the currently selected language in the commentaryAudio list.")]
        public string selectedLanguage = "en";

        [Range(0f, 1f)]
        [Tooltip("Commentary audio volume.")]
        public float commentaryVolume = 1.0f;

        [Header("Captions")]

        [Tooltip("Enable showing captions from loaded SRTs.")]
        public bool enableCaptions = true;

        [Header("Custom Background Audio Settings")]
        [Tooltip("Optional custom background audio tracks to override video audio.")]
        public List<AudioClip> customBackgroundAudio = new();

        [Tooltip("Enable using custom background audio tracks.")]
        public bool enableCustomBackgroundAudio = true;

        [Range(0f, 1f)]
        [Tooltip("Volume for custom background audio.")]
        public float customBackgroundVolume = 0.25f;

        [Header("UI Controls")]
        [Tooltip("Next video button.")]
        public Button nextButton;

        [Tooltip("Previous video button.")]
        public Button prevButton;

        [Tooltip("Home button (go to start).")]
        public Button homeButton;

        [Tooltip("Toggle to enable/disable commentary audio.")]
        public Toggle commentaryToggle;

        [Tooltip("Toggle to enable/disable captions.")]
        public Toggle captionsToggle;

        [Header("Optional Video Settings")]
        [Tooltip("Optional custom display names for each video.")]
        public List<string> videoDisplayNames = new();

        [Tooltip("Optional custom video lengths in seconds for each video. If specified, the video will end after this duration instead of relying on the clip's length. Only usable if 'autoAdvanceVideo' is enabled.")]
        public List<int> videoLengthsInSeconds = new();

        [Header("References")]
        [Tooltip("Optional title canvas manager used to show video titles.")]
        public TitleCanvasManager titleCanvasManager;

        public List<GameObject> xrControllers = new();

        // Private variables
        private int _currentIndex = 0;
        private int _selectedLanguageIndex = 0;
        private bool _isSpawn = true;
        private CaptionSource _captionSource;
        private readonly List<Coroutine> _runningCaptionCoroutines = new();
        private Coroutine _endVideoAfterSecondsCoroutine;
        private VideoPlayer _videoPlayer;
        private AudioSource _customBackgroundAudioSource;
        private AudioSource _commentaryAudioSource;
        private RenderTexture _renderTexture;
        private Material _skyboxMaterial;
        private TourSettings _tourSettings;

        /// <summary>
        /// Initialize display names, components and UI wiring.
        /// </summary>
        private void Awake()
        {
            InitializeVideoDisplayNames();
            SetupComponents();
            SetupUI();
            _videoPlayer.prepareCompleted += OnVideoPrepared;
        }

        /// <summary>
        /// Starts playback at the configured start index, and initializes camera position/rotation tracking for idle reset if mainCamera is assigned.
        /// </summary>
        private void Start()
        {
            _tourSettings = TourSettings.Instance;
            if (_tourSettings)
            {
                autoAdvanceVideo = _tourSettings.getAutoAdvanceVideo();
            }

            if (autoAdvanceVideo)
            {
                // disable title canvas
                if (titleCanvasManager)
                    titleCanvasManager.gameObject.SetActive(false);

                // disable left and right controllers
                foreach (GameObject controller in xrControllers)
                {
                    controller.SetActive(false);
                }
            }

            PlayVideoAtIndex(startIndex);
        }

        /// <summary>
        /// Ensure <see cref="videoDisplayNames"/> contains sensible values for every video.
        /// </summary>
        private void InitializeVideoDisplayNames()
        {
            int count = videos.Count;
            for (int i = 0; i < count; i++)
            {
                if (i < videoDisplayNames.Count && !string.IsNullOrEmpty(videoDisplayNames[i]))
                    videoDisplayNames[i] = GetVideoDisplayName(i);
                else if (i < videoDisplayNames.Count)
                    videoDisplayNames[i] = GetVideoDisplayName(i);
                else
                    videoDisplayNames.Add(GetVideoDisplayName(i));
            }
        }

        /// <summary>
        /// Set up required components such as VideoPlayer, AudioSources, CaptionSource, and skybox.
        /// </summary>
        private void SetupComponents()
        {
            if (hmdRemovalDetector)
            {
                if (!restartTourOnHeadsetRemoved)
                    hmdRemovalDetector.enabled = false;
                else
                {
                    hmdRemovalDetector.OnWake.AddListener(() =>
                    {
                        if (restartTourOnHeadsetRemoved)
                            PlayVideoAtIndex(startIndex);
                    });
                }
            }

            // Skybox
            if (!RenderSettings.skybox)
            {
                _skyboxMaterial = new Material(Shader.Find("Skybox/Panoramic"));
                RenderSettings.skybox = _skyboxMaterial;
            }
            else
            {
                _skyboxMaterial = RenderSettings.skybox;
            }

            // VideoPlayer
            _videoPlayer = GetComponent<VideoPlayer>();
            if (!_videoPlayer)
                _videoPlayer = gameObject.AddComponent<VideoPlayer>();

            _videoPlayer.isLooping = true;
            _videoPlayer.loopPointReached += OnVideoEnd;
            _videoPlayer.playOnAwake = false;

            if (!enableBackgroundAudio)
                _videoPlayer.SetDirectAudioVolume(0, 0f);
            else
                _videoPlayer.SetDirectAudioVolume(0, backgroundAudioVolume);

            // Custom background audio source
            _customBackgroundAudioSource = gameObject.AddComponent<AudioSource>();
            _customBackgroundAudioSource.playOnAwake = false;
            _customBackgroundAudioSource.loop = true;
            _customBackgroundAudioSource.spatialBlend = 0f;
            _customBackgroundAudioSource.volume = customBackgroundVolume;

            // Commentary audio source and language setup
            _selectedLanguageIndex = GetSelectedLanguageIndex(selectedLanguage);
            _commentaryAudioSource = gameObject.AddComponent<AudioSource>();
            _commentaryAudioSource.playOnAwake = false;
            _commentaryAudioSource.loop = false;
            _commentaryAudioSource.spatialBlend = 0f;
            _commentaryAudioSource.volume = commentaryVolume;

            // CaptionSource
            _captionSource = GetComponent<CaptionSource>();
            if (!_captionSource)
                _captionSource = gameObject.AddComponent<CaptionSource>();

            _captionSource.audioSource = _commentaryAudioSource;
            _captionSource.boundingObject = gameObject;

            // Ensure default rotations list covers all videos
            int videoCount = videos.Count;
            for (int i = defaultRotations.Count; i < videoCount; i++)
                defaultRotations.Add(0f);
        }

        /// <summary>
        /// Wire UI events to control methods.
        /// </summary>
        private void SetupUI()
        {
            if (nextButton)
                nextButton.onClick.AddListener(NextVideo);

            if (prevButton)
                prevButton.onClick.AddListener(PreviousVideo);

            if (homeButton)
                homeButton.onClick.AddListener(() => PlayVideoAtIndex(0));

            if (commentaryToggle)
                commentaryToggle.onValueChanged.AddListener(ToggleCommentaryAudio);

            if (captionsToggle)
                captionsToggle.onValueChanged.AddListener(ToggleCaptions);
        }

        /// <summary>
        /// Loads caption SRT and schedules caption display based on current playback position.
        /// </summary>
        /// <param name="srt">SRT file as a TextAsset.</param>
        /// <param name="currentTime">Current audio time (seconds) to offset scheduling.</param>
        private void LoadCaptionsFromSRT(TextAsset srt, double currentTime = 0)
        {
            ClearAllCaptions();

            if (!_captionSource || !srt)
                return;

            List<SubtitleBlock> subtitleBlocks = SRTParser.Load(srt);
            if (subtitleBlocks?.Count is 0)
                return;

            foreach (var subtitle in subtitleBlocks)
            {
                float start = (float)subtitle.From;
                float end = (float)subtitle.To;

                if (!(start >= currentTime))
                    continue;

                float delay = start - (float)currentTime;
                float duration = end - start;
                string text = subtitle.Text;

                Coroutine coroutine = StartCoroutine(PlayCaptionWithDelay(text, duration, delay));
                _runningCaptionCoroutines.Add(coroutine);
            }
        }

        /// <summary>
        /// Coroutine that waits for a delay then shows a timed caption.
        /// </summary>
        private IEnumerator PlayCaptionWithDelay(string text, float duration, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (enableCommentaryAudio && _captionSource)
                _captionSource.ShowTimedCaption(text, duration);
        }

        /// <summary>
        /// Request playback of a video by index. This sets up audio, captions, skybox and invokes events.
        /// </summary>
        /// <param name="index">Index of the video to play.</param>
        public void PlayVideoAtIndex(int index)
        {

            // Stop any scheduled video end coroutines before starting a new video to prevent overlap or unexpected behavior
            if (_endVideoAfterSecondsCoroutine != null)
            {
                StopCoroutine(_endVideoAfterSecondsCoroutine);
                _endVideoAfterSecondsCoroutine = null;
            }

            // Validate index early
            if (index < 0 || index >= videos.Count)
            {
                // If there are no videos and index == 0, still warn accordingly
                if (index != 0)
                    Debug.LogWarning($"Video index out of range: {index}");
                else
                    Debug.LogWarning("No videos assigned to TourManager!");
                return;
            }

            // Configure toggles based on available assets
            bool hasCaptions = index >= 0 && index < commentaryAudio[_selectedLanguageIndex].captionsList.Count && commentaryAudio[_selectedLanguageIndex].captionsList[index];
            if (captionsToggle)
                captionsToggle.interactable = hasCaptions;

            if (hasCaptions && captionsToggle)
                captionsToggle.isOn = enableCaptions;

            bool hasCommentary = index >= 0 && index < commentaryAudio[_selectedLanguageIndex].audioList.Count && commentaryAudio[_selectedLanguageIndex].audioList[index];
            if (commentaryToggle)
                commentaryToggle.interactable = hasCommentary;

            if (hasCommentary && commentaryToggle)
                commentaryToggle.isOn = enableCommentaryAudio;

            // Rotate XR origin if provided (use default rotation fallback)
            if (xrOrigin)
            {
                float yRot = (index >= 0 && index < defaultRotations.Count) ? defaultRotations[index] + 80f : 80f;
                xrOrigin.transform.rotation = Quaternion.Euler(transform.rotation.eulerAngles.x, yRot, transform.rotation.eulerAngles.z);
            }

            ClearAllCaptions();

            if (titleCanvasManager)
                titleCanvasManager.SetTitle(GetVideoDisplayName(index));

            _currentIndex = index;

            string path = Path.Combine(
                Application.streamingAssetsPath,
                videoFolderName,
                $"{videos[index].name}.{videos[index].extension.ToString().ToLower()}");

            _videoPlayer.source = VideoSource.Url;
            Debug.Log($"Attempting to play video at index {index}: {path}");
            _videoPlayer.url = path;
            _videoPlayer.Prepare();

            // Audio handling: on first spawn we want to delay starting audio until the video is ready
            if (_isSpawn)
                StartCoroutine(DelayedStartAudio(index));
            else
            {
                HandleCustomBackgroundAudio(index);
                HandleCommentaryAudio(index);
            }

            UpdateButtonStates();
            OnVideoChanged?.Invoke(_currentIndex);
            _isSpawn = false;
        }

        private void OnVideoPrepared(VideoPlayer vp)
        {
            if (_renderTexture != null)
            {
                vp.targetTexture = null;

                _renderTexture.Release();
                Destroy(_renderTexture);
                _renderTexture = null;
            }

            int width = (int)vp.width;
            int height = (int)vp.height;

            if (vp.width == 0 || vp.height == 0)
            {
                Debug.LogError("Video dimensions are invalid. Setting to default 3840x1920.");
                width = 3840;
                height = 1920;
            }

            Debug.Log($"Prepared video: {width}x{height}");

            _renderTexture = new RenderTexture(width, height, 0);
            _renderTexture.Create();

            vp.targetTexture = _renderTexture;

            if (_skyboxMaterial)
                _skyboxMaterial.SetTexture("_MainTex", _renderTexture);

            vp.Play();

            if (autoAdvanceVideo && videoLengthsInSeconds.Count > _currentIndex && videoLengthsInSeconds[_currentIndex] > 0)
            {
                int length = videoLengthsInSeconds[_currentIndex];
                _endVideoAfterSecondsCoroutine = StartCoroutine(EndVideoAfterSeconds(length));
            }
        }

        /// <summary>
        /// Coroutine that waits for a specified number of seconds before invoking the video end handler. This is used when custom video lengths are specified to auto-advance to the next video.
        /// </summary>
        /// <param name="length">The duration in seconds to wait before ending the video.</param>
        /// <returns></returns>
        private IEnumerator EndVideoAfterSeconds(int length)
        {
            yield return new WaitForSeconds(length);
            OnVideoEnd(_videoPlayer);
        }

        /// <summary>
        /// Handler for when the VideoPlayer reaches loop point / end.
        /// </summary>
        private void OnVideoEnd(VideoPlayer vp)
        {
            // Decide what to do next based on current index and settings
            if (_currentIndex >= videos.Count - 1 && restartTourAfterLastVideo)
            {
                PlayVideoAtIndex(startIndex);
                return;
            }

            // If auto-advance is enabled and there is a next video, play it
            if (autoAdvanceVideo)
            {
                if (_currentIndex + 1 < videos.Count)
                    PlayVideoAtIndex(_currentIndex + 1);
            }
        }

        /// <summary>
        /// Small delay used only to start audio after the first frame has been rendered.
        /// </summary>
        private IEnumerator DelayedStartAudio(int index)
        {
            yield return new WaitForEndOfFrame();
            HandleCustomBackgroundAudio(index);
            HandleCommentaryAudio(index);
        }

        /// <summary>
        /// Apply custom background audio for the provided index, or fallback to video audio based on settings.
        /// </summary>
        private void HandleCustomBackgroundAudio(int index)
        {
            _customBackgroundAudioSource.volume = customBackgroundVolume;

            if (!enableCustomBackgroundAudio)
            {
                _customBackgroundAudioSource.Stop();
                return;
            }

            bool hasCustom = (index >= 0 && index < customBackgroundAudio.Count) && customBackgroundAudio[index];
            if (hasCustom)
            {
                _customBackgroundAudioSource.clip = customBackgroundAudio[index];
                _customBackgroundAudioSource.Play();
                _videoPlayer.SetDirectAudioVolume(0, 0f);
                return;
            }

            _customBackgroundAudioSource.Stop();

            // If no custom audio available, allow the video's audio to play or silence it
            if (!enableBackgroundAudio)
                _videoPlayer.SetDirectAudioVolume(0, 0f);
            else
                _videoPlayer.SetDirectAudioVolume(0, backgroundAudioVolume);
        }

        /// <summary>
        /// Play or stop commentary audio based on current settings and load captions when enabled.
        /// </summary>
        private void HandleCommentaryAudio(int index)
        {
            _commentaryAudioSource.volume = commentaryVolume;

            bool shouldLoadCaptions = index >= 0 && index < commentaryAudio[_selectedLanguageIndex].captionsList.Count && commentaryAudio[_selectedLanguageIndex].captionsList[index] && enableCaptions;
            if (shouldLoadCaptions)
                LoadCaptionsFromSRT(commentaryAudio[_selectedLanguageIndex].captionsList[index]);

            if (!enableCommentaryAudio)
            {
                _commentaryAudioSource.Stop();
                return;
            }

            bool hasCommentary = index >= 0 && index < commentaryAudio[_selectedLanguageIndex].audioList.Count && commentaryAudio[_selectedLanguageIndex].audioList[index];
            if (hasCommentary)
            {
                _commentaryAudioSource.clip = commentaryAudio[_selectedLanguageIndex].audioList[index];
                _commentaryAudioSource.Play();
                return;
            }

            _commentaryAudioSource.Stop();
        }

        /// <summary>
        /// Toggle commentary audio on/off from UI.
        /// </summary>
        /// <param name="value">New toggle value.</param>
        private void ToggleCommentaryAudio(bool value)
        {
            enableCommentaryAudio = value;

            if (!enableCommentaryAudio)
            {
                _commentaryAudioSource.Stop();
                ClearAllCaptions();
                return;
            }

            HandleCommentaryAudio(_currentIndex);
        }

        /// <summary>
        /// Toggle captions on/off from UI and (re)load captions if necessary.
        /// </summary>
        /// <param name="value">New toggle value.</param>
        private void ToggleCaptions(bool value)
        {
            enableCaptions = value;

            if (!enableCaptions)
            {
                ClearAllCaptions();
                return;
            }

            if (commentaryAudio[_selectedLanguageIndex].captionsList?.Count > _currentIndex && commentaryAudio[_selectedLanguageIndex].captionsList[_currentIndex] && _commentaryAudioSource.clip)
            {
                double currentTime = _commentaryAudioSource.time;
                LoadCaptionsFromSRT(commentaryAudio[_selectedLanguageIndex].captionsList[_currentIndex], currentTime);
            }
        }

        /// <summary>
        /// Enable/disable UI buttons based on current index and content.
        /// </summary>
        private void UpdateButtonStates()
        {
            if (prevButton)
                prevButton.interactable = _currentIndex > 0;

            if (nextButton)
                nextButton.interactable = _currentIndex < videos.Count - 1;

            if (homeButton)
                homeButton.interactable = _currentIndex != 0;
        }

        /// <summary>
        /// Play next video if available.
        /// </summary>
        private void NextVideo()
        {
            if (_currentIndex + 1 < videos.Count)
                PlayVideoAtIndex(_currentIndex + 1);
        }

        /// <summary>
        /// Play previous video if available.
        /// </summary>
        private void PreviousVideo()
        {
            if (_currentIndex - 1 >= 0)
                PlayVideoAtIndex(_currentIndex - 1);
        }

        /// <summary>
        /// Return the current index (same as <see cref="CurrentVideoIndex"/>).
        /// </summary>
        /// <returns>Current video index.</returns>
        public int GetCurrentIndex() => _currentIndex;

        /// <summary>
        /// Returns a display name for the video at index. Prioritizes explicit display names, then clip names, then a fallback label.
        /// </summary>
        /// <param name="index">Index of the video.</param>
        /// <returns>Display name for the video.</returns>
        private string GetVideoDisplayName(int index)
        {
            if (videoDisplayNames?.Count > index && !string.IsNullOrEmpty(videoDisplayNames[index]))
                return videoDisplayNames[index];

            if (videos?.Count > index && !string.IsNullOrEmpty(videos[index].name))
                return videos[index].name;

            return $"Video {index + 1}";
        }

        /// <summary>
        /// Stops and clears scheduled caption coroutines and clears caption renderers.
        /// </summary>
        private void ClearAllCaptions()
        {
            for (int i = _runningCaptionCoroutines.Count - 1; i >= 0; i--)
            {
                Coroutine c = _runningCaptionCoroutines[i];
                if (c != null)
                    StopCoroutine(c);
            }
            _runningCaptionCoroutines.Clear();

            if (_captionSource && CaptionRenderManager.Instance && CaptionRenderManager.Instance.currentRenderer)
                CaptionRenderManager.Instance.ClearCaptions();
        }

        /// <summary>
        /// Returns the index of the currently selected language in the commentaryAudio list based on the selectedLanguage code. Defaults to 0 if not found.
        /// </summary>
        /// <param name="languageCode"></param>
        /// <returns></returns>
        public int GetSelectedLanguageIndex(string languageCode)
        {
            for (int i = 0; i < commentaryAudio.Count; i++)
            {
                if (commentaryAudio[i].languageCode == languageCode)
                    return i;
            }
            return 0; // Default to first language if not found
        }
        

        /// <summary>
        /// Change the currently selected language for commentary audio and captions. This will stop current commentary audio, clear captions, and load the new language's assets for the current video index.
        /// </summary>
        /// <param name="languageCode"></param>
        public void ChangeLanguage(string languageCode)
        {
            _selectedLanguageIndex = GetSelectedLanguageIndex(languageCode);
            selectedLanguage = commentaryAudio[_selectedLanguageIndex].languageCode;

            _commentaryAudioSource.Stop();
            ClearAllCaptions();

            HandleCommentaryAudio(_currentIndex);
        }

        /// <summary>
        /// Unsubscribe event handlers when destroyed.
        /// </summary>
        private void OnDestroy()
        {
            if (_videoPlayer){
                _videoPlayer.loopPointReached -= OnVideoEnd;
                _videoPlayer.prepareCompleted -= OnVideoPrepared;
            }
        }
    }
    
    [Serializable]
    public class VideoReference
    {
        public string name;
        public VideoExtension extension;
    }

    public enum VideoExtension
    {
        MP4,
        WebM,
        MKV
    }
}
