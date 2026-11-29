using System;
using System.Threading;
using HandOfFateAccess.Util;

namespace HandOfFateAccess.Updates {
	/// <summary>
	/// The once-per-session update check. <see cref="Start"/> runs the fetch of the
	/// mod's newest GitHub release on a background thread, so the request never blocks
	/// Unity's main thread. <see cref="Pump"/> runs on the main thread every frame: it
	/// logs the outcome once the fetch lands, and returns true exactly once, when a
	/// strictly newer release exists and the main menu has stayed on top for
	/// <see cref="MenuDwellSeconds"/>, so the notice queues behind the menu's own
	/// announcements instead of cutting into startup speech. A player who leaves the
	/// menu first hears it on the next return. Every failure (no network, a rate limit,
	/// a malformed response) ends in a log line and silence: the player can do nothing
	/// about it, and a false alarm would send them to the installer for nothing.
	///
	/// The fetch itself is injected (the plugin passes a WinHTTP GET), so this logic
	/// stays engine-free and testable. Logging happens only from <see cref="Pump"/>,
	/// never from the worker thread.
	/// </summary>
	public sealed class UpdateCheck {
		/// <summary>The release feed the installer also reads.</summary>
		public const string ReleaseHost = "api.github.com";
		public const string ReleasePath = "/repos/rashadnaqeeb/hand-of-fate-access/releases/latest";
		/// <summary>GitHub's API rejects requests without one. Carries no user data.</summary>
		public const string UserAgent = "HandOfFateAccess-update-check";

		/// <summary>
		/// How long the main menu must stay the active screen before the notice speaks:
		/// long enough for the screen name and the focused button to be queued first.
		/// </summary>
		internal const float MenuDwellSeconds = 1.5f;

		private readonly Func<string> _fetch;
		private readonly string _currentVersion;
		private readonly IClock _clock;
		private readonly Action<ThreadStart> _run;
		private bool _started;

		// Written by the worker before it raises _done; the volatile write publishes them.
		private string _json;
		private Exception _error;
		private volatile bool _done;

		private bool _resolved;
		private bool _newer;
		private bool _spoken;
		private float _menuSince = -1f;

		/// <param name="fetchReleaseJson">Returns the body of the latest-release response,
		/// throwing on any failure. Called once, off the main thread.</param>
		/// <param name="currentVersion">The running mod's version.</param>
		public UpdateCheck(Func<string> fetchReleaseJson, string currentVersion, IClock clock)
			: this(fetchReleaseJson, currentVersion, clock, RunInBackground) {
		}

		// Test seam: run the worker synchronously.
		internal UpdateCheck(Func<string> fetchReleaseJson, string currentVersion, IClock clock, Action<ThreadStart> run) {
			_fetch = fetchReleaseJson;
			_currentVersion = currentVersion;
			_clock = clock;
			_run = run;
		}

		/// <summary>True once a strictly newer release has been found.</summary>
		public bool UpdateAvailable => _newer;

		/// <summary>Start the background fetch. Only the first call does anything.</summary>
		public void Start() {
			if (_started) return;
			_started = true;
			_run(Work);
		}

		private void Work() {
			// Everything is caught: an exception escaping a background thread would take
			// the whole game down.
			try {
				_json = _fetch();
			} catch (Exception ex) {
				_error = ex;
			} finally {
				_done = true;
			}
		}

		private static void RunInBackground(ThreadStart work) {
			var thread = new Thread(work);
			thread.IsBackground = true;
			thread.Name = "HoFAccess update check";
			thread.Start();
		}

		/// <summary>
		/// Main-thread pump. <paramref name="onMainMenu"/> is whether the main menu is
		/// the active screen this frame. Returns true on the one frame the update
		/// notice should be spoken.
		/// </summary>
		public bool Pump(bool onMainMenu) {
			float now = _clock.Seconds;
			if (!onMainMenu)
				_menuSince = -1f;
			else if (_menuSince < 0f)
				_menuSince = now;

			if (!_resolved && _done)
				Resolve();

			if (!_newer || _spoken || _menuSince < 0f || now - _menuSince < MenuDwellSeconds)
				return false;
			_spoken = true;
			return true;
		}

		private void Resolve() {
			_resolved = true;
			if (_error != null) {
				Log.Warn("update check failed: " + _error.GetType().Name + ": " + _error.Message);
				return;
			}
			string tag = ReleaseVersion.ParseTagName(_json);
			if (tag == null) {
				Log.Warn("update check: no tag_name in the latest-release response");
				return;
			}
			ReleaseVersion latest = ReleaseVersion.TryParse(tag);
			ReleaseVersion current = ReleaseVersion.TryParse(_currentVersion);
			if (latest == null || current == null) {
				Log.Warn("update check: cannot compare release '" + tag + "' with running version '" + _currentVersion + "'");
				return;
			}
			_newer = latest.CompareTo(current) > 0;
			if (_newer)
				Log.Info("update check: release " + latest + " is newer than running " + current);
			else
				Log.Info("update check: up to date (running " + current + ", latest release " + latest + ")");
		}
	}
}
