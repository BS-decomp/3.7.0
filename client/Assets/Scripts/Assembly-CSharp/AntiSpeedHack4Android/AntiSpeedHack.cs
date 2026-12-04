using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace AntiSpeedHack4Android
{
	public class AntiSpeedHack : MonoBehaviour
	{
		public static OnDetectListener detectListener;

		private FileSystemWatcher watcher = new FileSystemWatcher();

		[DllImport("ash")]
		private static extern int doNothing(string path);

		private void Start()
		{
			VlalLog.Info("ash:disabled");
		}

		private void CreateFileWatcher(string path)
		{
			watcher.Path = path;
			watcher.NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastAccess | NotifyFilters.LastWrite;
			watcher.Created += OnDetected;
			watcher.EnableRaisingEvents = true;
		}

		private void OnDetected(object source, FileSystemEventArgs e)
		{
			watcher.EnableRaisingEvents = false;
			File.Delete(e.FullPath);
			if (detectListener != null)
			{
				detectListener();
			}
		}
	}
}
