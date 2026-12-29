import { Linking } from "react-native";
import Constants from "expo-constants";
import { File, Paths } from "expo-file-system";
import * as Notifications from "expo-notifications";
import type { PushDevice, PushPermission } from "./pushState";

// Must match the plugin's defaultChannel in app.config.js, which FCM uses for background messages.
const channel = "care-reminders";

function createChannel() {
  return Notifications.setNotificationChannelAsync(channel, {
    name: "Care reminders",
    importance: Notifications.AndroidImportance.DEFAULT,
    lockscreenVisibility: Notifications.AndroidNotificationVisibility.PRIVATE,
  });
}

function permission(
  status: Notifications.NotificationPermissionsStatus,
): PushPermission {
  return { granted: status.granted, canAskAgain: status.canAskAgain };
}

const withdrawalNote = () => new File(Paths.document, "push-withdrawal-pending");

function createDevice(): PushDevice {
  // Without a handler Android shows nothing while the app is open.
  Notifications.setNotificationHandler({
    handleNotification: async () => ({
      shouldShowBanner: true,
      shouldShowList: true,
      shouldPlaySound: false,
      shouldSetBadge: false,
    }),
  });
  return {
    permission: async () =>
      permission(await Notifications.getPermissionsAsync()),
    request: async () => {
      // Android 13 shows the prompt only after the app has a channel.
      await createChannel();
      return permission(await Notifications.requestPermissionsAsync());
    },
    token: async () => {
      await createChannel();
      return String((await Notifications.getDevicePushTokenAsync()).data);
    },
    onToken: (listener) => {
      const subscription = Notifications.addPushTokenListener((token) =>
        listener(String(token.data)),
      );
      return () => subscription.remove();
    },
    onTap: (listener) => {
      function deliver(response: Notifications.NotificationResponse) {
        Notifications.clearLastNotificationResponse();
        listener(response.notification.request.content.data?.path);
      }
      const subscription =
        Notifications.addNotificationResponseReceivedListener(deliver);
      // A tap that launched the app arrived before this listener existed.
      const launched = Notifications.getLastNotificationResponse();
      if (launched) deliver(launched);
      return () => subscription.remove();
    },
    unregister: () => Notifications.unregisterForNotificationsAsync(),
    openSettings: () => Linking.openSettings(),
    withdrawal: {
      pending: () => withdrawalNote().exists,
      mark: (pending) => {
        const note = withdrawalNote();
        if (pending) note.create({ intermediates: true, overwrite: true });
        else if (note.exists) note.delete();
      },
    },
  };
}

// A build without Firebase configuration cannot obtain a token, so it offers no push at all.
export const pushDevice: PushDevice | null =
  Constants.expoConfig?.extra?.push === true ? createDevice() : null;
