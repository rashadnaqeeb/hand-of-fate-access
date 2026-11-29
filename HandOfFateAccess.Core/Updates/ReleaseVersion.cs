using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HandOfFateAccess.Updates {
	/// <summary>
	/// A semantic version as the update check reads it: the release tag GitHub reports
	/// ("v1.2.1") and the running mod's version ("1.2.1"). Hand-rolled because net35 has
	/// no Version.TryParse, and System.Version rejects the "v" prefix and a pre-release
	/// suffix. Ordering follows semver precedence: numeric parts first (a missing part
	/// counts as 0, so "1.2" equals "1.2.0"), then a pre-release sorts below its release,
	/// and build metadata after "+" is ignored.
	/// </summary>
	public sealed class ReleaseVersion : IComparable<ReleaseVersion> {
		// No RegexOptions.Compiled: Unity 5.3's Mono rejects it at construction.
		private static readonly Regex TagPattern = new Regex("\"tag_name\"\\s*:\\s*\"([^\"]*)\"");

		private readonly int[] _numbers;
		private readonly string[] _prerelease;

		private ReleaseVersion(int[] numbers, string[] prerelease) {
			_numbers = numbers;
			_prerelease = prerelease;
		}

		/// <summary>
		/// The release tag out of a GitHub "latest release" JSON body, or null when the
		/// body carries no tag_name. The tag is returned as written ("v1.2.1").
		/// </summary>
		public static string ParseTagName(string releaseJson) {
			if (string.IsNullOrEmpty(releaseJson)) return null;
			Match match = TagPattern.Match(releaseJson);
			return match.Success ? match.Groups[1].Value : null;
		}

		/// <summary>
		/// Read "1.2.1", "v1.2.1", "1.3.0-beta.2" or "1.2.1+build" into a version; null
		/// when the text is not one. One to four numeric parts are accepted.
		/// </summary>
		public static ReleaseVersion TryParse(string text) {
			if (text == null) return null;
			string s = text.Trim();
			if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V'))
				s = s.Substring(1);

			int plus = s.IndexOf('+');
			if (plus >= 0)
				s = s.Substring(0, plus);

			string[] prerelease = new string[0];
			int dash = s.IndexOf('-');
			if (dash >= 0) {
				prerelease = s.Substring(dash + 1).Split('.');
				foreach (string identifier in prerelease) {
					if (identifier.Length == 0) return null;
				}
				s = s.Substring(0, dash);
			}

			string[] parts = s.Split('.');
			if (parts.Length < 1 || parts.Length > 4) return null;
			var numbers = new int[parts.Length];
			for (int i = 0; i < parts.Length; i++) {
				if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
					return null;
			}
			return new ReleaseVersion(numbers, prerelease);
		}

		/// <summary>
		/// True only when <paramref name="latest"/> is strictly newer than
		/// <paramref name="current"/>. Equal versions, an older release, or text that
		/// does not parse as a version are all false: a false alarm would send the
		/// player to the installer for nothing.
		/// </summary>
		public static bool IsNewer(string current, string latest) {
			ReleaseVersion c = TryParse(current);
			ReleaseVersion l = TryParse(latest);
			return c != null && l != null && l.CompareTo(c) > 0;
		}

		public int CompareTo(ReleaseVersion other) {
			int length = Math.Max(_numbers.Length, other._numbers.Length);
			for (int i = 0; i < length; i++) {
				int a = i < _numbers.Length ? _numbers[i] : 0;
				int b = i < other._numbers.Length ? other._numbers[i] : 0;
				if (a != b) return a.CompareTo(b);
			}

			// A release outranks any pre-release of the same numbers.
			bool mine = _prerelease.Length > 0;
			bool theirs = other._prerelease.Length > 0;
			if (!mine || !theirs)
				return mine == theirs ? 0 : (mine ? -1 : 1);

			int count = Math.Min(_prerelease.Length, other._prerelease.Length);
			for (int i = 0; i < count; i++) {
				int cmp = CompareIdentifier(_prerelease[i], other._prerelease[i]);
				if (cmp != 0) return cmp;
			}
			return _prerelease.Length.CompareTo(other._prerelease.Length);
		}

		// Semver pre-release identifiers: numeric ones compare as numbers and sort below
		// alphanumeric ones, which compare in ASCII order.
		private static int CompareIdentifier(string a, string b) {
			bool aNumeric = long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out long aValue);
			bool bNumeric = long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out long bValue);
			if (aNumeric && bNumeric) return aValue.CompareTo(bValue);
			if (aNumeric) return -1;
			if (bNumeric) return 1;
			return string.CompareOrdinal(a, b);
		}

		public override string ToString() {
			string core = string.Join(".", Array.ConvertAll(_numbers, n => n.ToString(CultureInfo.InvariantCulture)));
			return _prerelease.Length > 0 ? core + "-" + string.Join(".", _prerelease) : core;
		}
	}
}
