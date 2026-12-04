using System;
using System.IO;
using System.Text;
using UnityEngine;

public static class VlalLog
{
	private static readonly object Sync = new object();
	private static StreamWriter Writer;
	private static bool Started;

	public static void Init()
	{
		if (Started)
		{
			return;
		}
		Started = true;
		try
		{
			string path = Path.Combine(Application.persistentDataPath, "vlal-log.txt");
			Writer = new StreamWriter(path, false, Encoding.UTF8);
			Writer.AutoFlush = true;
		}
		catch (Exception)
		{
			Writer = null;
		}
		try
		{
			Application.logMessageReceived += OnUnityLog;
		}
		catch (Exception)
		{
		}
		try
		{
			AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
		}
		catch (Exception)
		{
		}
		Info("=== start " + Application.version + " ===");
		try
		{
			DeviceInfo = "device=" + SystemInfo.deviceModel + " os=" + SystemInfo.operatingSystem + " mem=" + SystemInfo.systemMemorySize + " cores=" + SystemInfo.processorCount + " gfx=" + SystemInfo.graphicsDeviceName + " gmem=" + SystemInfo.graphicsMemorySize + " screen=" + Screen.width + "x" + Screen.height;
			Info(DeviceInfo);
		}
		catch (Exception)
		{
		}
		try
		{
			Application.lowMemory += OnLowMemory;
		}
		catch (Exception)
		{
		}
	}

	public static string DeviceInfo = "";

	private static void OnLowMemory()
	{
		Info("LOW-MEMORY");
	}

	public static void SendDeviceInfo()
	{
		Info("dev " + DeviceInfo);
	}

	private static void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
	{
		Info("UNHANDLED " + e.ExceptionObject);
	}

	private static void OnUnityLog(string message, string stack, LogType type)
	{
		if (type == LogType.Log)
		{
			return;
		}
		Info("[" + type + "] " + message + (string.IsNullOrEmpty(stack) ? "" : "\n" + stack));
	}

	public static void Info(string message)
	{
		string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + message;
		lock (Sync)
		{
			try
			{
				if (Writer != null)
				{
					Writer.WriteLine(line);
				}
			}
			catch (Exception)
			{
			}
		}
		try
		{
			NetClient client = NetClient.Instance;
			if (client != null)
			{
				client.Diag(message);
			}
		}
		catch (Exception)
		{
		}
	}
}
