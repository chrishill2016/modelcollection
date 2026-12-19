# Android app

The Android app is the same app as the website, installed on the phone. It shows the same screens, but:

- **Everything is on the phone.** Cars and photos are kept in a database on the phone (SQLite), and the app itself is installed, so it opens and works instantly with no signal at all.
- **Syncing happens in the background** with Firebase, the same cloud data as the website. Each request gives up after 20 seconds (90 for a photo), so a weak signal never holds anything up. Changes wait on the phone and go up the next time there's a usable connection.
- **Sign-in uses the phone's own Google account picker**, and stays signed in offline.
- **Take photo / Choose photos** use the phone's own camera and gallery.

It's a .NET MAUI Blazor Hybrid app (`src/ModelCollection.Mobile`). The screens come from `src/ModelCollection.Core`, shared with the website. The phone's database and the Firebase REST client are in `src/ModelCollection.Native`. The same project can build for iPhone later (on a Mac).

## Installing it

Each merge to `main` publishes a release called **Android 1.0.N** on the repository's [Releases page](https://github.com/chrishill2016/modelcollection/releases). On the phone:

1. Open the Releases page and tap **ModelCars-1.0.N.apk** under the latest release.
2. Open the download. The first time, Android asks to allow installs from the browser: allow it, then go back and tap **Install**.
3. Open **Model Cars**, tap **Sign in**, and pick the Google account.

To update, install the newer APK the same way. It installs over the old one and keeps everything.

Pull requests also build the APK. It's attached to the PR's **Android app** check run under *Artifacts*, so you can try a change before merging.

## One-time setup

This needs doing once, before the first release. It takes about 10 minutes.

### 1. Make a signing key

Android only installs updates signed with the same key, and Google sign-in is tied to it. Open [Cloud Shell](https://shell.cloud.google.com) and run:

```bash
keytool -genkeypair -keystore modelcars.keystore -alias modelcars -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=Model Cars"
```

Pick a password when asked (write it down). Then:

```bash
keytool -list -v -keystore modelcars.keystore -alias modelcars | grep SHA1
base64 -w0 modelcars.keystore > modelcars.keystore.txt
cloudshell download modelcars.keystore
cloudshell download modelcars.keystore.txt
```

Copy the **SHA1** fingerprint it prints (`AB:CD:...`). Keep `modelcars.keystore` and its password somewhere safe, like Google Drive. If it's lost, the app has to be uninstalled and reinstalled with a new key (the data is safe in the cloud).

### 2. Add the key to GitHub

Repo → Settings → Secrets and variables → Actions → **Secrets** → New repository secret:

- `ANDROID_KEYSTORE_BASE64`: the contents of `modelcars.keystore.txt`
- `ANDROID_KEYSTORE_PASSWORD`: the password from step 1

### 3. Register the Android app with Firebase

[Firebase console](https://console.firebase.google.com) → the project → ⚙️ **Project settings** → **General** → scroll to **Your apps** → **Add app** → **Android**:

- Android package name: `io.github.chrishill2016.modelcars`
- Click **Register app**. Skip downloading `google-services.json` and the remaining steps; the app doesn't need them.

Then add the signing key's fingerprint. **Google sign-in doesn't work without it.** The "Debug signing certificate" box on the register form is optional and easy to miss, so add it here instead:

1. Back in **Project settings** → **General** → **Your apps**, select the Android app (`io.github.chrishill2016.modelcars`).
2. Under **SHA certificate fingerprints**, click **Add fingerprint**.
3. Paste the SHA1 from step 1 (`AB:CD:...`) and click **Save**.

This takes effect within a few minutes and doesn't need a new build.

### 4. Give the app the Google client ID

Firebase console → **Authentication** → **Sign-in method** → **Google** → expand **Web SDK configuration** → copy the **Web client ID** (it ends in `.apps.googleusercontent.com`).

Repo → Settings → Secrets and variables → Actions → **Variables** → New variable `FIREBASE_WEB_CLIENT_ID` with that value. The other `FIREBASE_*` variables are shared with the website and are already set.

### 5. Build

Merge the PR (or run **Actions → Android app → Run workflow**). The release appears on the Releases page a few minutes later.

## If sign-in fails

- **"Developer console is not set up correctly"** or error 10: the SHA-1 in Firebase (step 3) doesn't match the signing key, or `FIREBASE_WEB_CLIENT_ID` is wrong. Check both, then rebuild.
- **"API key not valid"** or a 403 on sign-in: the Firebase API key is restricted to websites. In Google Cloud Console → APIs & Services → Credentials, open the *Browser key* and set **Application restrictions** to *None* (the Firestore and Storage rules still protect the data).
- **"No Google account found"**: add the Google account in the phone's Settings → Accounts.

## Building locally

Needs the .NET 10 SDK, the Android workload and Java 17:

```bash
dotnet workload install maui-android
dotnet build src/ModelCollection.Mobile -f net10.0-android -t:InstallAndroidDependencies -p:AcceptAndroidSDKLicenses=true
dotnet build src/ModelCollection.Mobile -f net10.0-android
```

The phone project isn't in `ModelCollection.slnx`, so `dotnet build` and `dotnet test` at the root still work without the Android workload.
