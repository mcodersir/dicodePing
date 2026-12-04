package ir.dicode.fixture.upgradedata;

import android.app.Activity;
import android.app.Instrumentation;
import android.app.LocaleManager;
import android.content.Context;
import android.os.Build;
import android.os.Bundle;
import android.os.LocaleList;
import android.os.Process;
import java.lang.reflect.Method;
import java.util.List;
import java.util.regex.Pattern;
import org.json.JSONObject;

/** Emulator data fixture. Verifies production storage via exact installed app APIs, not marker files. */
public final class UpgradeProbe extends Instrumentation {
    private static final String APP = "ir.dicode.ping.fdroid";
    private static final String FOX = "com.v2ray.ang.core.FoxAccounts";
    private static final String ACCOUNT = "com.v2ray.ang.core.FoxAccount";
    private static final String APP_LOCALE = "com.v2ray.ang.handler.AppLocaleManager";
    private static final String MMKV = "com.v2ray.ang.handler.MmkvManager";
    private static final Pattern NONCE = Pattern.compile("[0-9a-f]{32}");
    private static final Pattern GUID = Pattern.compile("[A-Za-z0-9_-]{1,128}");
    private static final String COUNTRY = "DE";
    private static final String LANGUAGE = "fa";
    private static final String LANGUAGE_KEY = "pref_language";
    private Bundle args;
    private String stage = "setup";

    @Override public void onCreate(Bundle parameters) {
        super.onCreate(parameters);
        args = parameters;
        start();
    }

    @Override public void onStart() {
        Bundle report = new Bundle();
        try {
            Context target = getTargetContext();
            check(APP.equals(target.getPackageName()), "target package");
            check(Process.myUid() == target.getApplicationInfo().uid, "instrumentation UID");
            String phase = args.getString("phase", "");
            String nonce = args.getString("nonce", "");
            check(NONCE.matcher(nonce).matches(), "synthetic nonce");
            check("seed".equals(phase) || "verify".equals(phase), "fixture phase");
            ClassLoader loader = target.getClassLoader();
            Class<?> accountClass = loader.loadClass(ACCOUNT);
            Object fox = singleton(loader, FOX);
            Object mmkv = singleton(loader, MMKV);
            call(mmkv, "initialize", new Class<?>[]{Context.class}, target);
            String profileId;
            String subscriptionId;
            if ("seed".equals(phase)) {
                stage = "seed-real-vault";
                List<?> existing = (List<?>) call(fox, "list", new Class<?>[]{Context.class}, target);
                check(existing.isEmpty(), "must seed only a disposable clean target");
                JSONObject state = new JSONObject().put("email", nonce + "@upgrade-fixture.invalid")
                    .put("access_token", "synthetic-local-only-" + nonce);
                JSONObject quota = new JSONObject().put("quota_max", 2048L).put("quota_remaining", 1024L);
                Object account = accountClass.getConstructor(String.class, String.class, JSONObject.class, JSONObject.class)
                    .newInstance(nonce, COUNTRY, state, quota);
                call(fox, "save", new Class<?>[]{Context.class, accountClass, boolean.class}, target, account, true);
                stage = "seed-real-profile";
                profileId = (String) call(fox, "sync", new Class<?>[]{Context.class, accountClass}, target, account);
                Object profile = required(call(mmkv, "decodeServerConfig", new Class<?>[]{String.class}, profileId));
                subscriptionId = (String) getter(profile, "getSubscriptionId");
                stage = "seed-real-settings";
                // The normal picker maintains both the app setting and Android's per-app language.
                // This headless fixture has no active AppCompat delegate to forward the choice.
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    target.getSystemService(LocaleManager.class)
                        .setApplicationLocales(LocaleList.forLanguageTags(LANGUAGE));
                }
                call(singleton(loader, APP_LOCALE), "setApplicationLanguage",
                    new Class<?>[]{String.class}, LANGUAGE);
            } else {
                profileId = args.getString("profile", "");
                subscriptionId = args.getString("subscription", "");
            }
            check(profileId != null && subscriptionId != null && GUID.matcher(profileId).matches() &&
                GUID.matcher(subscriptionId).matches(), "fixture stable IDs");
            checkState(target, fox, mmkv, nonce, profileId, subscriptionId);
            report.putString("stream", "\nPASS_UPGRADE_DATA:" + phase + ":" + nonce + ":" + profileId + ":" + subscriptionId + "\n");
            finish(Activity.RESULT_OK, report);
        } catch (Exception | AssertionError | LinkageError error) {
            // Fixed stage/type only. Never print account objects, decrypted contents, or exception messages.
            report.putString("stream", "\nFAIL_UPGRADE_DATA:" + stage + ":" + error.getClass().getSimpleName() + "\n");
            finish(Activity.RESULT_CANCELED, report);
        }
    }

    private void checkState(Context target, Object fox, Object mmkv, String nonce,
        String profileId, String subscriptionId) throws Exception {
        stage = "read-decrypted-vault";
        Object account = required(call(fox, "get", new Class<?>[]{Context.class, String.class}, target, nonce));
        check(nonce.equals(getter(account, "getId")) && COUNTRY.equals(getter(account, "getCountry")), "vault identity");
        JSONObject state = (JSONObject) getter(account, "getState");
        JSONObject quota = (JSONObject) getter(account, "getInfo");
        check((nonce + "@upgrade-fixture.invalid").equals(state.getString("email")) &&
            ("synthetic-local-only-" + nonce).equals(state.getString("access_token")), "vault fields");
        check(quota.getLong("quota_max") == 2048 && quota.getLong("quota_remaining") == 1024, "vault metadata");

        stage = "read-real-setting";
        check(LANGUAGE.equals(call(mmkv, "decodeSettingsString", new Class<?>[]{String.class}, LANGUAGE_KEY)), "language");

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            stage = "read-framework-app-locale";
            LocaleList locales = target.getSystemService(LocaleManager.class).getApplicationLocales();
            check(!locales.isEmpty() && LANGUAGE.equals(locales.get(0).getLanguage()), "framework language");
        }

        stage = "read-real-subscription";
        Object subscription = required(call(mmkv, "decodeSubscription", new Class<?>[]{String.class}, subscriptionId));
        check(("dicode-fox://" + nonce).equals(getter(subscription, "getUrl")) &&
            Boolean.FALSE.equals(getter(subscription, "getAutoUpdate")), "subscription");

        stage = "read-real-profile";
        Object profile = required(call(mmkv, "decodeServerConfig", new Class<?>[]{String.class}, profileId));
        check(subscriptionId.equals(getter(profile, "getSubscriptionId")) && nonce.equals(getter(profile, "getFoxAccountId"))
            && COUNTRY.equals(getter(profile, "getFoxCountry")) && "127.0.0.1".equals(getter(profile, "getServer")), "profile");
        List<?> ids = (List<?>) call(mmkv, "decodeServerList", new Class<?>[]{String.class}, subscriptionId);
        check(ids.size() == 1 && profileId.equals(ids.get(0)), "profile membership");
        String rawProfile = (String) call(mmkv, "decodeServerRaw", new Class<?>[]{String.class}, profileId);
        JSONObject foxMetadata = new JSONObject(rawProfile).getJSONObject("dicodeFox");
        check(nonce.equals(foxMetadata.getString("accountId")) && COUNTRY.equals(foxMetadata.getString("country")),
            "raw profile identity");
    }

    private static Object singleton(ClassLoader loader, String name) throws Exception {
        return loader.loadClass(name).getField("INSTANCE").get(null);
    }

    private static Object getter(Object object, String name) throws Exception {
        return call(object, name, new Class<?>[0]);
    }

    private static Object call(Object object, String name, Class<?>[] types, Object... parameters) throws Exception {
        Method method = object.getClass().getMethod(name, types);
        return method.invoke(object, parameters);
    }

    private static void check(boolean test, String label) {
        if (!test) throw new AssertionError(label);
    }

    private static Object required(Object value) {
        if (value == null) throw new AssertionError("missing fixture data");
        return value;
    }
}
