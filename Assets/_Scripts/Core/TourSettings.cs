using UnityEngine;
using StudioXRCL.VirtualTour.Utilities;
using System.Collections;
using System.Collections.Generic;
using TMPro;

namespace StudioXRCL.VirtualTour.Core
{
    public class TourSettings : MonoBehaviour
    {
        public List<string> tourSceneNames = new() { "Main Tour" };
        public static TourSettings Instance { get; private set; }
        public TMP_Dropdown tourListDropdown;
        private bool _autoAdvanceVideo = false;
        private string _selectedTour = "Main Tour";

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        public void Start()
        {
            tourListDropdown.onValueChanged.AddListener(delegate { SetSelectedTourIndex(); });
            for (int i = 0; i < tourSceneNames.Count; i++)
            {
                tourListDropdown.options.Add(new TMP_Dropdown.OptionData(tourSceneNames[i]));
            }
        }

        public void SetAutoAdvanceVideo(bool value)
        {
            _autoAdvanceVideo = value;
        }

        private void SetSelectedTourIndex()
        {
            _selectedTour = tourSceneNames[tourListDropdown.value];
        }

        public void StartTour()
        {
            SceneChanger.ChangeScene(_selectedTour);
        }

        public bool getAutoAdvanceVideo()
        {
            return _autoAdvanceVideo;
        }

    }
}