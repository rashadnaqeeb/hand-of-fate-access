using System;
using HandOfFateAccess.Updates;
using Xunit;

namespace HandOfFateAccess.Tests {
	public class ReleaseVersionTests {
		[Theory]
		[InlineData("1.2.1", "1.2.2")]
		[InlineData("1.2.1", "1.3.0")]
		[InlineData("1.2.1", "2.0.0")]
		[InlineData("1.2.1", "v1.2.2")]
		[InlineData("1.2.9", "1.2.10")] // numeric, not string, order
		[InlineData("1.2", "1.2.1")]
		[InlineData("1.3.0-beta", "1.3.0")] // a release outranks its pre-release
		[InlineData("1.3.0-beta.2", "1.3.0-beta.10")]
		[InlineData("1.3.0-alpha", "1.3.0-beta")]
		[InlineData("1.3.0-beta", "1.3.0-beta.1")]
		[InlineData("1.3.0-1", "1.3.0-alpha")] // numeric identifiers sort below alphanumeric
		public void Newer_release_is_newer(string current, string latest) {
			Assert.True(ReleaseVersion.IsNewer(current, latest));
			Assert.False(ReleaseVersion.IsNewer(latest, current));
		}

		[Theory]
		[InlineData("1.2.1", "1.2.1")]
		[InlineData("1.2.1", "v1.2.1")]
		[InlineData("1.2.1", "V1.2.1")]
		[InlineData("1.2.1", "1.2.1+build.7")] // build metadata has no precedence
		[InlineData("1.2.0", "1.2")]
		[InlineData("1.2.1", " v1.2.1 ")]
		public void Same_version_is_not_newer(string current, string latest) {
			Assert.False(ReleaseVersion.IsNewer(current, latest));
			Assert.False(ReleaseVersion.IsNewer(latest, current));
		}

		[Theory]
		[InlineData("1.2.1", "1.2.0")]
		[InlineData("1.2.1", "1.2.1-rc.1")]
		[InlineData("2.0.0", "1.99.99")]
		public void Older_release_is_not_newer(string current, string latest) {
			Assert.False(ReleaseVersion.IsNewer(current, latest));
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("v")]
		[InlineData("latest")]
		[InlineData("1.x.0")]
		[InlineData("1..2")]
		[InlineData("1.2.3.4.5")]
		[InlineData("1.2.3-")]
		[InlineData("1.2.3-beta..1")]
		[InlineData("-1.2.3")]
		[InlineData("99999999999.0.0")]
		public void Unparseable_text_is_rejected(string text) {
			Assert.Null(ReleaseVersion.TryParse(text));
		}

		[Theory]
		[InlineData("not-a-version")]
		[InlineData("")]
		public void Unparseable_release_never_counts_as_newer(string latest) {
			Assert.False(ReleaseVersion.IsNewer("1.2.1", latest));
			Assert.False(ReleaseVersion.IsNewer(latest, "1.2.1"));
		}

		[Fact]
		public void Parsed_version_prints_without_prefix_or_build() {
			Assert.Equal("1.2.1", ReleaseVersion.TryParse("v1.2.1+abc").ToString());
			Assert.Equal("1.3.0-beta.2", ReleaseVersion.TryParse("1.3.0-beta.2").ToString());
		}

		[Fact]
		public void Tag_is_read_from_release_json() {
			const string json = "{\"url\":\"https://api.github.com/x\",\"id\":1,\"tag_name\" : \"v1.3.0\",\"name\":\"Hand of Fate Access 1.3.0\"}";
			Assert.Equal("v1.3.0", ReleaseVersion.ParseTagName(json));
		}

		[Theory]
		[InlineData("{\"message\":\"Not Found\"}")]
		[InlineData("")]
		[InlineData(null)]
		public void Missing_tag_reads_null(string json) {
			Assert.Null(ReleaseVersion.ParseTagName(json));
		}
	}

	public class UpdateCheckTests {
		private readonly FakeClock _clock = new FakeClock();

		private static string Release(string tag) => "{\"tag_name\":\"" + tag + "\",\"draft\":false}";

		// The worker runs synchronously, so the result is in place before the first pump.
		private UpdateCheck Started(Func<string> fetch, string current = "1.2.1") {
			var check = new UpdateCheck(fetch, current, _clock, work => work());
			check.Start();
			return check;
		}

		[Fact]
		public void Newer_release_speaks_once_after_the_menu_dwell() {
			UpdateCheck check = Started(() => Release("v1.3.0"));
			_clock.Seconds = 10f;
			Assert.False(check.Pump(onMainMenu: true));
			_clock.Seconds = 10f + UpdateCheck.MenuDwellSeconds - 0.1f;
			Assert.False(check.Pump(onMainMenu: true));
			_clock.Seconds = 10f + UpdateCheck.MenuDwellSeconds;
			Assert.True(check.Pump(onMainMenu: true));
			Assert.True(check.UpdateAvailable);

			// Never again this session, even across later menu visits.
			_clock.Seconds = 20f;
			Assert.False(check.Pump(onMainMenu: true));
			check.Pump(onMainMenu: false);
			_clock.Seconds = 30f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 40f;
			Assert.False(check.Pump(onMainMenu: true));
		}

		[Fact]
		public void Never_speaks_off_the_main_menu() {
			UpdateCheck check = Started(() => Release("v1.3.0"));
			for (int i = 0; i < 10; i++) {
				_clock.Seconds = i * 5f;
				Assert.False(check.Pump(onMainMenu: false));
			}
		}

		[Fact]
		public void Leaving_the_menu_restarts_the_dwell() {
			UpdateCheck check = Started(() => Release("v1.3.0"));
			_clock.Seconds = 0f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 1f;
			Assert.False(check.Pump(onMainMenu: false)); // a dialogue or the next screen took over
			_clock.Seconds = 2f;
			Assert.False(check.Pump(onMainMenu: true));
			_clock.Seconds = 2f + UpdateCheck.MenuDwellSeconds;
			Assert.True(check.Pump(onMainMenu: true));
		}

		[Fact]
		public void Result_landing_after_the_dwell_speaks_on_arrival() {
			string body = null;
			Action deliver = null;
			var check = new UpdateCheck(() => body, "1.2.1", _clock, work => deliver = () => work());
			check.Start();
			_clock.Seconds = 0f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 5f;
			Assert.False(check.Pump(onMainMenu: true)); // still fetching

			body = Release("v1.2.2");
			deliver();
			Assert.True(check.Pump(onMainMenu: true));
		}

		[Theory]
		[InlineData("v1.2.1")]
		[InlineData("1.2.1")]
		[InlineData("v1.2.0")]
		[InlineData("v1.2.1-rc.1")]
		[InlineData("nightly")]
		public void Same_older_or_unreadable_release_stays_silent(string tag) {
			UpdateCheck check = Started(() => Release(tag));
			_clock.Seconds = 0f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 100f;
			Assert.False(check.Pump(onMainMenu: true));
			Assert.False(check.UpdateAvailable);
		}

		[Fact]
		public void Failed_fetch_stays_silent() {
			UpdateCheck check = Started(() => throw new System.IO.IOException("HTTP status 403"));
			_clock.Seconds = 0f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 100f;
			Assert.False(check.Pump(onMainMenu: true));
		}

		[Fact]
		public void Response_without_a_tag_stays_silent() {
			UpdateCheck check = Started(() => "{\"message\":\"API rate limit exceeded\"}");
			_clock.Seconds = 0f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 100f;
			Assert.False(check.Pump(onMainMenu: true));
		}

		[Fact]
		public void Unreadable_running_version_stays_silent() {
			UpdateCheck check = Started(() => Release("v9.0.0"), current: "dev");
			_clock.Seconds = 0f;
			check.Pump(onMainMenu: true);
			_clock.Seconds = 100f;
			Assert.False(check.Pump(onMainMenu: true));
		}

		[Fact]
		public void Fetch_runs_only_once() {
			int calls = 0;
			UpdateCheck check = Started(() => { calls++; return Release("v1.2.1"); });
			check.Start();
			check.Start();
			Assert.Equal(1, calls);
		}

		[Fact]
		public void Default_constructor_fetches_off_the_calling_thread() {
			int callerThread = Environment.CurrentManagedThreadId;
			int fetchThread = callerThread;
			var fetched = new System.Threading.ManualResetEvent(false);
			var check = new UpdateCheck(() => {
				fetchThread = Environment.CurrentManagedThreadId;
				fetched.Set();
				return Release("v1.3.0");
			}, "1.2.1", _clock);
			check.Start();
			Assert.True(fetched.WaitOne(TimeSpan.FromSeconds(5)));
			Assert.NotEqual(callerThread, fetchThread);
		}
	}
}
