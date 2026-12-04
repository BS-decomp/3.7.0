using UnityEngine;

namespace Prime31
{
	public class GoogleIAB
	{
		private static AndroidJavaObject _plugin;

		private static bool _available;

		static GoogleIAB()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return;
			}
			try
			{
				using (AndroidJavaClass androidJavaClass = new AndroidJavaClass("com.prime31.GoogleIABPlugin"))
				{
					_plugin = androidJavaClass.CallStatic<AndroidJavaObject>("instance", new object[0]);
					_available = _plugin != null;
				}
			}
			catch (System.Exception e)
			{
				_plugin = null;
				_available = false;
				Debug.LogWarning("[IAB] plugin unavailable: " + e.Message);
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
				Debug.LogWarning("[IAB] " + method + " failed: " + e.Message);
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
				Debug.LogWarning("[IAB] " + method + " failed: " + e.Message);
				return default(T);
			}
		}

		public static void enableLogging(bool shouldEnable)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				if (shouldEnable)
				{
					Debug.LogWarning("YOU HAVE ENABLED HIGH DETAIL LOGS. DO NOT DISTRIBUTE THE GENERATED APK PUBLICLY. IT WILL DUMP SENSITIVE INFORMATION TO THE CONSOLE!");
				}
				SafeCall("enableLogging", shouldEnable);
			}
		}

		public static void setAutoVerifySignatures(bool shouldVerify)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("setAutoVerifySignatures", shouldVerify);
			}
		}

		public static void init(string publicKey)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("init", publicKey);
			}
		}

		public static void unbindService()
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("unbindService");
			}
		}

		public static bool areSubscriptionsSupported()
		{
			if (Application.platform != RuntimePlatform.Android)
			{
				return false;
			}
			return SafeCall<bool>("areSubscriptionsSupported", new object[0]);
		}

		public static void queryInventory(string[] skus)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("queryInventory", new object[1] { skus });
			}
		}

		public static void purchaseProduct(string sku)
		{
			purchaseProduct(sku, string.Empty);
		}

		public static void purchaseProduct(string sku, string developerPayload)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("purchaseProduct", sku, developerPayload);
			}
		}

		public static void consumeProduct(string sku)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("consumeProduct", sku);
			}
		}

		public static void consumeProducts(string[] skus)
		{
			if (Application.platform == RuntimePlatform.Android)
			{
				SafeCall("consumeProducts", new object[1] { skus });
			}
		}
	}
}
