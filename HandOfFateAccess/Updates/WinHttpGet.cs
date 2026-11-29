using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HandOfFateAccess.Updates {
	/// <summary>
	/// A blocking HTTPS GET through Windows' own WinHTTP, for the update check's worker
	/// thread. The managed stack cannot do this request: Unity 5.3's old Mono speaks at
	/// most TLS 1.0 and ships no trusted root store, while api.github.com requires TLS
	/// 1.2. WinHTTP uses the OS's Schannel and certificate store (TLS 1.2 on by default
	/// from Windows 8.1, so every Windows 10/11 machine), is in every Windows install,
	/// needs no child process or console window, and takes the system proxy settings.
	/// Every failure throws with the failing call and its Win32 error, for the caller
	/// to log.
	///
	/// WinHTTP is WINAPI (stdcall, the DllImport default) and returns the 4-byte Win32
	/// BOOL, so its results marshal as UnmanagedType.Bool, unlike Tolk's 1-byte C++ bool.
	/// Handles are opened synchronous (no WINHTTP_FLAG_ASYNC), which is why this must
	/// only run off the main thread.
	/// </summary>
	internal static class WinHttpGet {
		private const uint WINHTTP_ACCESS_TYPE_DEFAULT_PROXY = 0;
		// System and per-user proxy settings, WPAD included; Windows 8.1 and later.
		private const uint WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY = 4;
		private const uint WINHTTP_FLAG_SECURE = 0x00800000;
		private const uint WINHTTP_QUERY_STATUS_CODE = 19;
		private const uint WINHTTP_QUERY_FLAG_NUMBER = 0x20000000;
		private const ushort INTERNET_DEFAULT_HTTPS_PORT = 443;

		private const int ResolveTimeoutMs = 5000;
		private const int ConnectTimeoutMs = 5000;
		private const int SendTimeoutMs = 5000;
		private const int ReceiveTimeoutMs = 10000;
		// A release response is a few kilobytes; anything past this is not one.
		private const int MaxBodyBytes = 1024 * 1024;

		/// <summary>GET https://host/path and return the body as UTF-8 text; throws
		/// unless the server answers 200.</summary>
		public static string Fetch(string host, string path, string userAgent) {
			IntPtr session = IntPtr.Zero, connect = IntPtr.Zero, request = IntPtr.Zero;
			try {
				session = WinHttpOpen(userAgent, WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, null, null, 0);
				// Windows 7 and 8 reject the automatic-proxy access type.
				if (session == IntPtr.Zero)
					session = WinHttpOpen(userAgent, WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, null, null, 0);
				Check(session != IntPtr.Zero, "WinHttpOpen");
				Check(WinHttpSetTimeouts(session, ResolveTimeoutMs, ConnectTimeoutMs, SendTimeoutMs, ReceiveTimeoutMs), "WinHttpSetTimeouts");

				connect = WinHttpConnect(session, host, INTERNET_DEFAULT_HTTPS_PORT, 0);
				Check(connect != IntPtr.Zero, "WinHttpConnect");
				request = WinHttpOpenRequest(connect, "GET", path, null, null, IntPtr.Zero, WINHTTP_FLAG_SECURE);
				Check(request != IntPtr.Zero, "WinHttpOpenRequest");

				Check(WinHttpSendRequest(request, IntPtr.Zero, 0, IntPtr.Zero, 0, 0, IntPtr.Zero), "WinHttpSendRequest");
				Check(WinHttpReceiveResponse(request, IntPtr.Zero), "WinHttpReceiveResponse");

				uint status = 0;
				uint statusSize = sizeof(uint);
				Check(WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
					IntPtr.Zero, ref status, ref statusSize, IntPtr.Zero), "WinHttpQueryHeaders");
				if (status != 200)
					throw new IOException("HTTP status " + status);

				return Encoding.UTF8.GetString(ReadBody(request));
			} finally {
				if (request != IntPtr.Zero) WinHttpCloseHandle(request);
				if (connect != IntPtr.Zero) WinHttpCloseHandle(connect);
				if (session != IntPtr.Zero) WinHttpCloseHandle(session);
			}
		}

		private static byte[] ReadBody(IntPtr request) {
			var body = new MemoryStream();
			var buffer = new byte[8192];
			while (true) {
				uint available;
				Check(WinHttpQueryDataAvailable(request, out available), "WinHttpQueryDataAvailable");
				if (available == 0) break;
				uint toRead = Math.Min(available, (uint)buffer.Length);
				uint read;
				Check(WinHttpReadData(request, buffer, toRead, out read), "WinHttpReadData");
				if (read == 0) break;
				body.Write(buffer, 0, (int)read);
				if (body.Length > MaxBodyBytes)
					throw new IOException("response larger than " + MaxBodyBytes + " bytes");
			}
			return body.ToArray();
		}

		private static void Check(bool ok, string call) {
			if (!ok)
				throw new IOException(call + " failed, Win32 error " + Marshal.GetLastWin32Error());
		}

		[DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr WinHttpOpen(string pszAgentW, uint dwAccessType, string pszProxyW, string pszProxyBypassW, uint dwFlags);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpSetTimeouts(IntPtr hInternet, int nResolveTimeout, int nConnectTimeout, int nSendTimeout, int nReceiveTimeout);

		[DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr WinHttpConnect(IntPtr hSession, string pswzServerName, ushort nServerPort, uint dwReserved);

		[DllImport("winhttp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr WinHttpOpenRequest(IntPtr hConnect, string pwszVerb, string pwszObjectName, string pwszVersion, string pwszReferrer, IntPtr ppwszAcceptTypes, uint dwFlags);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpSendRequest(IntPtr hRequest, IntPtr lpszHeaders, uint dwHeadersLength, IntPtr lpOptional, uint dwOptionalLength, uint dwTotalLength, IntPtr dwContext);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpReceiveResponse(IntPtr hRequest, IntPtr lpReserved);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpQueryHeaders(IntPtr hRequest, uint dwInfoLevel, IntPtr pwszName, ref uint lpBuffer, ref uint lpdwBufferLength, IntPtr lpdwIndex);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpQueryDataAvailable(IntPtr hRequest, out uint lpdwNumberOfBytesAvailable);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpReadData(IntPtr hRequest, [Out] byte[] lpBuffer, uint dwNumberOfBytesToRead, out uint lpdwNumberOfBytesRead);

		[DllImport("winhttp.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool WinHttpCloseHandle(IntPtr hInternet);
	}
}
