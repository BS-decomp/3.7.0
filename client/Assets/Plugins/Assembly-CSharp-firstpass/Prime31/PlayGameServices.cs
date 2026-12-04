using System.Collections.Generic;
using UnityEngine;

namespace Prime31
{
	public class PlayGameServices
	{
		private static AndroidJavaObject _plugin;

		private static bool _available;

		static PlayGameServices()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			try
			{
				using (AndroidJavaClass androidJavaClass = new AndroidJavaClass("com.prime31.PlayGameServicesPlugin"))
				{
					_plugin = androidJavaClass.CallStatic<AndroidJavaObject>("instance", new object[0]);
					_available = _plugin != null;
				}
			}
			catch (System.Exception e)
			{
				_plugin = null;
				_available = false;
				Debug.LogWarning("[PGS] plugin unavailable: " + e.Message + "\n" + System.Environment.StackTrace);
			}
		}

		private static void SafeCall(string method, params object[] args)
		{
			if (!_available || _plugin == null)
			{
				return;
			}
			try
			{
				_plugin.Call(method, args);
			}
			catch (System.Exception e)
			{
				Debug.LogWarning("[PGS] " + method + " failed: " + e.Message);
			}
		}

		private static T SafeCall<T>(string method, params object[] args)
		{
			if (!_available || _plugin == null)
			{
				return default(T);
			}
			try
			{
				return _plugin.Call<T>(method, args);
			}
			catch (System.Exception e)
			{
				Debug.LogWarning("[PGS] " + method + " failed: " + e.Message);
				return default(T);
			}
		}

		public static string getAuthToken(string scope)
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return null;
			}
			return SafeCall<string>("getAuthToken", new object[1] { scope });
		}

		public static string getGamesServerAuthCode(string serverClientId)
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return null;
			}
			return SafeCall<string>("getGamesServerAuthCode", new object[1] { serverClientId });
		}

		public static void setAchievementToastSettings(GPGToastPlacement placement, int offset)
		{
			setToastSettings(placement);
		}

		public static void setWelcomeBackToastSettings(GPGToastPlacement placement, int offset)
		{
			setToastSettings(placement);
		}

		public static void setMaxSnapshotConflictResolveRetries(int maxRetries)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("setMaxSnapshotConflictResolveRetries", maxRetries);
			}
		}

		public static void enableDebugLog(bool shouldEnable)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("enableDebugLog", shouldEnable);
			}
		}

		public static void setToastSettings(GPGToastPlacement placement)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("setToastSettings", (int)placement);
			}
		}

		public static string getLaunchInvitation()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return null;
			}
			return SafeCall<string>("getLaunchInvitation", new object[0]);
		}

		public static void init(string clientId, bool requestAppStateScope, bool fetchMetadataAfterAuthentication = true, bool pauseUnityWhileShowingFullScreenViews = true)
		{
		}

		public static void attemptSilentAuthentication()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("attemptSilentAuthentication");
			}
		}

		public static void authenticate()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("authenticate");
			}
		}

		public static void signOut()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("signOut");
			}
		}

		public static bool isSignedIn()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return false;
			}
			return SafeCall<bool>("isSignedIn", new object[0]);
		}

		public static GPGPlayerInfo getLocalPlayerInfo()
		{
			GPGPlayerInfo result = new GPGPlayerInfo();
			if (Application.platform != RuntimePlatform.Android)
			{
				return result;
			}
			string json = SafeCall<string>("getLocalPlayerInfo", new object[0]);
			if (string.IsNullOrEmpty(json))
			{
				return result;
			}
			return Json.decode<GPGPlayerInfo>(json);
		}

		public static void loadPlayer(string playerId)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadPlayer", playerId);
			}
		}

		public static void loadPlayerStats(bool forceReload = false)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadPlayerStats", forceReload);
			}
		}

		public static void reloadAchievementAndLeaderboardData()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadBasicModelData");
			}
		}

		public static void loadProfileImageForUri(string uri)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadProfileImageForUri", uri);
			}
		}

		public static void showShareDialog(string prefillText = null, string urlToShare = null)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showShareDialog", prefillText, urlToShare);
			}
		}

		public static void showAchievements()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showAchievements");
			}
		}

		public static void revealAchievement(string achievementId)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("revealAchievement", achievementId);
			}
		}

		public static void unlockAchievement(string achievementId, bool showsCompletionNotification = true)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("unlockAchievement", achievementId, showsCompletionNotification);
			}
		}

		public static void incrementAchievement(string achievementId, int numSteps)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("incrementAchievement", achievementId, numSteps);
			}
		}

		public static List<GPGAchievementMetadata> getAllAchievementMetadata()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return new List<GPGAchievementMetadata>();
			}
			string json = SafeCall<string>("getAllAchievementMetadata", new object[0]);
			if (string.IsNullOrEmpty(json))
			{
				return new List<GPGAchievementMetadata>();
			}
			return Json.decode<List<GPGAchievementMetadata>>(json);
		}

		public static void showLeaderboard(string leaderboardId)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showLeaderboard", leaderboardId);
			}
		}

		public static void showLeaderboards()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showLeaderboards");
			}
		}

		public static void submitScore(string leaderboardId, long score, string scoreTag = "")
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("submitScore", leaderboardId, score, scoreTag);
			}
		}

		public static void loadScoresForLeaderboard(string leaderboardId, GPGLeaderboardTimeScope timeScope, bool isSocial, bool personalWindow)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadScoresForLeaderboard", leaderboardId, (int)timeScope, isSocial, personalWindow);
			}
		}

		public static void loadMoreScoresForLeaderboard(string leaderboardId)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadMoreScoresForLeaderboard", leaderboardId);
			}
		}

		public static void loadCurrentPlayerLeaderboardScore(string leaderboardId, GPGLeaderboardTimeScope timeScope, bool isSocial)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadCurrentPlayerLeaderboardScore", leaderboardId, (int)timeScope, isSocial);
			}
		}

		public static List<GPGLeaderboardMetadata> getAllLeaderboardMetadata()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return new List<GPGLeaderboardMetadata>();
			}
			string json = SafeCall<string>("getAllLeaderboardMetadata", new object[0]);
			if (string.IsNullOrEmpty(json))
			{
				return new List<GPGLeaderboardMetadata>();
			}
			return Json.decode<List<GPGLeaderboardMetadata>>(json);
		}

		public static void loadAllEvents()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadAllEvents");
			}
		}

		public static void incrementEvent(string eventId, int steps)
		{
			if (Application.platform == RuntimePlatform.Android && steps > 0)
			{
				SafeCall("incrementEvent", eventId, steps);
			}
		}

		public static void loadAllQuests()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadAllQuests");
			}
		}

		public static void showStateChangedPopup(string questId)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showStateChangedPopup", questId);
			}
		}

		public static void showQuestList()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showQuestList");
			}
		}

		public static void claimQuestMilestone(string questId, string questMilestoneId)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("claimQuest", questId, questMilestoneId);
			}
		}

		public static void showSnapshotList(int maxSavedGamesToShow, string title, bool allowAddButton, bool allowDelete)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("showSnapshotList", maxSavedGamesToShow, title, allowAddButton, allowDelete);
			}
		}

		public static void saveSnapshot(string snapshotName, bool createIfMissing, byte[] data, string description, GPGSnapshotConflictPolicy conflictPolicy = GPGSnapshotConflictPolicy.MostRecentlyModified)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("saveSnapshot", snapshotName, createIfMissing, data, description, (int)conflictPolicy);
			}
		}

		public static void loadSnapshot(string snapshotName)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("loadSnapshot", snapshotName);
			}
		}

		public static void deleteSnapshot(string snapshotName)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("deleteSnapshot", snapshotName);
			}
		}
	}
}
