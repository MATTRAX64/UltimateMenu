// Guides players through the gesture that opens the VR menu.

using UnityEngine;

namespace UltimateMenu
{
    // First launch tutorial (VR): until the opening gesture succeeds,
    // the 3D panel in front of the player shows the tutorial instead of the menu.
    public partial class GorillaInterface
    {
        // Profile value (Profile.json): 1 = tutorial done, 0 = in progress, missing = never started.
        const string PREF_TUTORIAL_DONE = "MUM_TutorialDone";

        bool _tutorial, _tutorialDone;
        float _tutorialRetryAt;
        ShakeState _tutLeftState, _tutRightState;
        float _tutLeftTimer, _tutRightTimer;
        // Larger than the menu: it has to be read from the first second.
        const float TutorialScale = 1.3f, TutorialWaitDelay = 40f;
        bool _tutorialGlides, _tutorialOverWalls;
        float _tutorialShownFor;
        Vector3 _tutorialHead;

        // Someone who does not manage the gesture can put the tutorial away until the next start of the game.
        internal bool TutorialCanWait => _tutorialShownFor > TutorialWaitDelay;

        internal bool TutorialActive => _tutorial && _open;

        // 0 = waiting for "down", 1 = "down" detected, waiting for "up".
        internal int TutorialStep => _tutLeftState == ShakeState.WentDown || _tutRightState == ShakeState.WentDown ? 1 : 0;

        // Shown hand: the one whose stick just went down, otherwise the configured one.
        internal bool TutorialLeft
        {
            get
            {
                if (_tutLeftState == ShakeState.WentDown) return true;
                if (_tutRightState == ShakeState.WentDown) return false;
                return MenuLeft;
            }
        }

        void LoadTutorialState()
        {
            // No key in the profile => never done => show the tutorial.
            _tutorialDone = MenuPrefs.HasKey(PREF_TUTORIAL_DONE) && MenuPrefs.GetInt(PREF_TUTORIAL_DONE, 0) == 1 && MenuUI.OpenedOnce;
        }

        internal void RestartTutorial()
        {
            if (_open || ClosingCast) CloseMenu(immediate: true, silent: true);
            _tutorial = _tutorialDone = false; _tutorialShownFor = 0f;
            _tutorialRetryAt = Time.unscaledTime + 1f;
            MenuPrefs.SetInt(PREF_TUTORIAL_DONE, 0);
        }

        void UpdateFirstRunTutorial()
        {
            // A wall between the player and the tutorial must not hide it.
            if (_tutorialOverWalls != _tutorial && _vrPanelMaterial != null)
            {
                _tutorialOverWalls = _tutorial;
                _vrPanelMaterial.SetInt("unity_GUIZTestMode", (int)(_tutorial ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.LessEqual));
            }
            if (_tutorialDone) return;

            // The PC screen and the headset show the same window: the menu opened on the PC comes first.
            if (MenuUI.Instance != null && MenuUI.Instance.ScreenOpen)
            {
                if (_tutorial) HideTutorial();
                return;
            }

            if (!_tutorial)
            {
                if (_open || _playerHead == null || VRRig.LocalRig == null) return;
                if (Time.unscaledTime < _tutorialRetryAt) return;
                if (!UnityEngine.XR.XRSettings.isDeviceActive) return; // PC player: no controller to show
                if (!MenuPrefs.HasKey(PREF_TUTORIAL_DONE)) MenuPrefs.SetInt(PREF_TUTORIAL_DONE, 0);
                _tutorial = true;
                _tutLeftState = _tutRightState = ShakeState.Neutral;
                _tutLeftTimer = _tutRightTimer = 0f;
                OpenMenu();
                _openingActive = false;
                UpdateFollow(); // Anchor at the current headset pose before the first texture is shown.
                _tutorialHead = _playerHead.position; _tutorialGlides = false;
                return;
            }

            // Panel closed by force (too far, dropped, capture...): put it back in front of the player a little later.
            if (!_open) { _tutorial = false; _tutorialRetryAt = Time.unscaledTime + 1.5f; return; }

            _tutorialShownFor += Time.unscaledDeltaTime;
            bool leftDone = TutorialGesture(ref _tutLeftState, ref _tutLeftTimer, _debugStickL);
            bool rightDone = TutorialGesture(ref _tutRightState, ref _tutRightTimer, _debugStickR);
            if (!leftDone && !rightDone) return;

            // The hand that succeeded becomes the menu hand.
            if (leftDone != MenuLeft) SetMenuLeft(leftDone);
            TutorialLearned();
            EndShake(1.2f); // moving the stick a little more must not close the menu right away
            OpenMenu();     // the real menu replaces the tutorial
        }

        // Same gesture as the real opening: stick down then up, within the configured delay.
        bool TutorialGesture(ref ShakeState state, ref float timer, Vector2 stick)
        {
            // The delay starts when the stick leaves the bottom, however long it was held there.
            if (state == ShakeState.WentDown && stick.y <= -_shakeThreshold) timer = _shakeWindow;
            if (timer > 0f)
            {
                timer -= Time.unscaledDeltaTime;
                if (timer <= 0f) state = ShakeState.Neutral;
            }
            if (state == ShakeState.Neutral)
            {
                if (stick.y <= -_shakeThreshold) { state = ShakeState.WentDown; timer = _shakeWindow; }
            }
            else if (state == ShakeState.WentDown && stick.y >= _shakeThreshold)
            {
                state = ShakeState.Neutral; timer = 0f;
                return true;
            }
            return false;
        }

        // The gesture is known: the tutorial does not come back.
        void TutorialLearned()
        {
            if (_tutorialDone) return;
            _tutorial = false; _tutorialDone = true;
            _tutLeftState = _tutRightState = ShakeState.Neutral;
            MenuPrefs.SetInt(PREF_TUTORIAL_DONE, 1);
            MenuPrefs.Save();
        }

        void HideTutorial()
        {
            _tutorial = false; _tutorialRetryAt = Time.unscaledTime + 1.5f;
            CloseMenu(immediate: true, silent: true);
        }

        void PostponeTutorial()
        {
            HideTutorial();
            _tutorialRetryAt = float.PositiveInfinity;
        }

        // Stays in place while it can be read, and glides back in front of the player as soon as it is out of view or too far.
        void FollowTutorial()
        {
            if (!_tutorial || !_anchored || _playerHead == null) return;
            Vector3 head = _playerHead.position, moved = head - _tutorialHead;
            _tutorialHead = head;
            PoseInFront(out Vector3 pos, out Quaternion rot);
            if (_tutorialGlides) _targetPos += moved; // keeps up with a running player
            else if (Vector3.Distance(_targetPos, pos) < .6f * _size && Vector3.Angle(_targetPos - head, pos - head) < 35f) return;
            _tutorialGlides = true;
            float dt = Mathf.Max(Time.unscaledDeltaTime, .001f), blend = 1f - Mathf.Exp(-7f * dt);
            if (Vector3.Distance(_targetPos, pos) > 3f * _size) blend = 1f;
            _targetPos = head + Vector3.Slerp(_targetPos - head, pos - head, blend);
            _targetRot = Quaternion.Slerp(_targetRot, rot, blend);
            SetMenuPose(_targetPos, _targetRot);
            if (Vector3.Distance(_targetPos, pos) < .04f * _size && moved.magnitude / dt < .3f * _size) _tutorialGlides = false;
        }
    }
}
