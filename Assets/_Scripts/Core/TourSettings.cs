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
        private string _selectedTour;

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

            if (tourSceneNames.Count > 0)
                _selectedTour = tourSceneNames[0];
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
            if (_selectedTour == null)
            {
                Debug.LogError("No tour selected. Please select a tour from the dropdown.");
                return;
            }
            
            SceneChanger.ChangeScene(_selectedTour);
        }

        public bool getAutoAdvanceVideo()
        {
            return _autoAdvanceVideo;
        }

    }
}