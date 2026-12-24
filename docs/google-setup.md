# Google setup

Savefile Sync stores saves in your own Google Drive. For that, Google wants the app to have a login key, which is a
small JSON file. You make it once, it takes about 10 minutes, and you don't need to set up billing.

Use Chrome or Edge if you can. In Firefox with extensions, some of these pages can load broken.

## 1. Create a project

Open [New project](https://console.cloud.google.com/projectcreate), type any name and press **Create**. Check that this
project is selected at the top of the page for all the steps below.

## 2. Turn on the Drive API

Open the [Google Drive API](https://console.cloud.google.com/apis/library/drive.googleapis.com) and press **Enable**. If it
says **Manage**, it's already on.

## 3. Fill in the consent screen

Open [Google Auth Platform](https://console.cloud.google.com/auth/overview) and press **Get started**.

| Field | What to enter |
| --- | --- |
| App name | `Savefile Sync` |
| User support email | Your email |
| Audience | **External** |
| Contact information | Your email |

Agree to the policy and press **Create**. External doesn't make anything public. It means any Google account may be used,
and it's the only choice for a normal Gmail account.

## 4. Allow your account

Open [Audience](https://console.cloud.google.com/auth/audience). Under **Test users**, press **Add users**, enter the Google
account you'll sync with and save. Without this Google answers "Access blocked".

## 5. Create the key

1. Open [Clients](https://console.cloud.google.com/auth/clients) and press **Create client**.
2. Choose **Desktop app** as the type. Other types don't work.
3. Name it `Savefile Sync` and press **Create**.
4. Press **Download JSON** before you close the popup. Google may not show the secret again.

You don't need an API key or a service account.

## 6. Sign in

1. Start Savefile Sync, press **Choose key file** and pick the JSON file.
2. Press **Continue with Google** and sign in with the account from step 4.
3. If Google warns that the app isn't verified, that's your own app. Press **Continue**, or **Advanced** first.
4. Leave the Google Drive permission ticked.

On another PC, repeat only this step, with the same key file and the same account.

## Staying signed in

While the app is in "Testing", Google ends the login after 7 days. Your saves stay where they are, you just press
**Continue with Google** again.

To avoid that, press **Publish app** on the [Audience](https://console.cloud.google.com/auth/audience) page. If the button is
grey, Google wants more details on the [Branding](https://console.cloud.google.com/auth/branding) page first. Publishing
doesn't list the app anywhere.

## If something goes wrong

| What you see | What to do |
| --- | --- |
| Access blocked, Error 403: access_denied | Add your account under **Test users** (step 4), then sign in again |
| **Publish app** is grey | Skip it and use a test user, or complete the Branding page |
| "The Google Drive API isn't turned on" | Do step 2 in the same project as the key |
| "That isn't a desktop app login key" | Create a new client with type **Desktop app** (step 5) |
| "Savefile Sync needs the Google Drive permission" | Sign in again and leave the permission ticked |
| Signed out after a week | See [Staying signed in](#staying-signed-in) |
| Google Cloud page is cut off or squashed | Turn off extensions for the page, or use another browser |
| Signed in, but the library is empty on the new PC | Use the same Google account and a key from the same project |

## Is this safe?

- The app can only reach its own hidden folder in your Drive, none of your other files.
- The key identifies the app, not you. Someone who has it still can't see your saves, but they could use up your project's
  limits, so keep it private and never commit it.
- Everyone should make their own key. If you share the app, share the exe from the releases page, which has no key inside.
