using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using InstaloaderSharp.Http;
using InstaloaderSharp.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace InstaloaderSharp.Tests
{
    /// <summary>
    /// Downloads of media of which Instagram no longer has all files, answered by a local server in place of Instagram
    /// (no internet access needed).
    /// </summary>
    [TestClass]
    public class MissingMediaTests
    {
        /// <summary>What Instagram gives in place of a picture that no longer exists.</summary>
        private const string Placeholder = "https://static.cdninstagram.com/rsrc.php/null.jpg?random=['R', 'y']";

        private static HttpListener _listener;
        private static string _base;
        private static readonly List<string> Requests = new List<string>();
        private string _directory;
        private Instaloader _loader;

        [ClassInitialize]
        public static void StartServer(TestContext context)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _base = "http://127.0.0.1:" + port + "/";
            _listener = new HttpListener();
            _listener.Prefixes.Add(_base);
            _listener.Start();
            new Thread(Serve) { IsBackground = true }.Start();
        }

        [ClassCleanup]
        public static void StopServer()
        {
            _listener.Close();
        }

        private static void Serve()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = _listener.GetContext();
                }
                catch (Exception)
                {
                    return;
                }
                string path = ctx.Request.Url.AbsolutePath;
                lock (Requests)
                    Requests.Add(path);
                if (path.StartsWith("/x/"))
                    ctx.Response.ContentType = path.EndsWith(".mp4") ? "video/mp4" : "image/jpeg";
                else
                    // The post details and the media info have the media without pictures too.
                    ctx.Response.ContentType = "application/json";
                if (path == "/www.instagram.com/")
                    ctx.Response.ContentType = "text/html";
                byte[] bytes = Encoding.UTF8.GetBytes(path.StartsWith("/x/") ? "file"
                    : path == "/www.instagram.com/" ? "<html><script>[\"DTSGInitialData\",[],{\"token\":\"dtsg\"}],[\"LSD\",[],{\"token\":\"lsd\"}],{\"IG_USER_EIMU\":\"17841\"}</script></html>"
                    : path.Contains("graphql") ? "{\"data\":{\"xdt_api__v1__media__shortcode__web_info\":{\"items\":[" + _details + "]}},\"status\":\"ok\"}"
                    : "{}");
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.Close();
            }
        }

        private static string _details;

        [TestInitialize]
        public void Init()
        {
            lock (Requests)
                Requests.Clear();
            Session.SendToForTests = url => _base + url.Substring("https://".Length);
            _directory = Path.Combine(Path.GetTempPath(), "igsharp_" + Guid.NewGuid().ToString("N"));
            _loader = NewLoader(null);
        }

        private Instaloader NewLoader(string filenamePattern)
        {
            var loader = new Instaloader(sleep: false, quiet: true, maxConnectionAttempts: 1, filenamePattern: filenamePattern,
                                         dirnamePattern: _directory.Replace('\\', '/'), postMetadataTxtPattern: "",
                                         storyitemMetadataTxtPattern: "");
            loader.Context.UpdateCookies(new[]
            {
                new KeyValuePair<string, string>("sessionid", "1234%3Aabc%3A1"),
                new KeyValuePair<string, string>("ds_user_id", "1234"),
                new KeyValuePair<string, string>("csrftoken", "token")
            });
            loader.Context.Username = "someuser";
            return loader;
        }

        [TestCleanup]
        public void Cleanup()
        {
            Session.SendToForTests = null;
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        private string Files
        {
            get
            {
                return !Directory.Exists(_directory) ? "" : string.Join(" ", Directory.GetFiles(_directory).Select(Path.GetFileName)
                    .Select(f => f.Replace("2018-07-17_19-44-58_UTC", "T")).OrderBy(f => f, StringComparer.Ordinal));
            }
        }

        private string Errors { get { return string.Join(" | ", _loader.Context.ErrorLog); } }

        private static string Pictures(params string[] urls)
        {
            return "\"image_versions2\":{\"candidates\":[" + string.Join(",", urls.Select(u => "{\"url\":\"" + u + "\"}")) + "]}";
        }

        private static string Videos(params string[] urls)
        {
            return "\"video_versions\":[" + string.Join(",", urls.Select(u => "{\"url\":\"" + u + "\"}")) + "]";
        }

        private const string User = "\"user\":{\"pk\":\"25025320\",\"username\":\"otheruser\",\"is_private\":false,\"full_name\":\"O\"," +
                                    "\"profile_pic_url\":\"https://x/p.jpg\"}";

        private static string Media(int type, string content)
        {
            return "{\"pk\":1825668768391764808,\"id\":\"1825668768391764808_25025320\",\"code\":\"BlWFBJxhBtI\",\"media_type\":" + type +
                   ",\"taken_at\":1531856698,\"has_liked\":false,\"like_count\":1,\"video_duration\":1.0,\"view_count\":1," + User + "," +
                   content + "}";
        }

        /// <summary>A story item as the app's reels_media gives it.</summary>
        private StoryItem Item(Instaloader loader, int type, string content)
        {
            JObject media = PyJson.Loads(Media(type, content)).AsObject();
            return new StoryItem(loader.Context, Story.StoryItemNodeFromIphoneItem(media),
                                 Profile.FromIphoneStruct(loader.Context, (JObject)media["user"]));
        }

        private Post PostOf(int type, string content)
        {
            _details = Media(type, content);
            return Post.FromIphoneStruct(_loader.Context, PyJson.Loads(_details).AsObject());
        }

        private static string CarouselItem(int type, string content)
        {
            return "{\"pk\":\"1\",\"code\":\"BlWE8qHhJlB\",\"media_type\":" + type + "," + content + "}";
        }

        [TestMethod]
        public void StoryVideoWithoutCoverIsSaved()
        {
            // As Instagram listed an item of a highlight, on which the download stopped with IndexError.
            foreach (string pictures in new[] { Pictures(), Pictures(Placeholder), "\"image_versions2\":null" })
            {
                Cleanup();
                Init();
                Assert.IsTrue(_loader.DownloadStoryitem(Item(_loader, 2, pictures + "," + Videos("https://x/1.mp4")), "t"));
                Assert.AreEqual("T.json.xz T.mp4", Files, pictures);
                Assert.AreEqual("Video thumbnail of <StoryItem 1825668768391764808>: Instagram returned no picture of " +
                                "<StoryItem 1825668768391764808>.", Errors);
                CollectionAssert.AreEqual(new[] { "/x/1.mp4" }, Requests, "no further request for the cover");
            }
        }

        [TestMethod]
        public void StoryVideoWithCoverIsSaved()
        {
            _loader.DownloadStoryitem(Item(_loader, 2, Pictures("https://x/1.jpg") + "," + Videos("https://x/1.mp4")), "t");
            Assert.AreEqual("T.jpg T.json.xz T.mp4", Files);
            Assert.AreEqual("", Errors);
        }

        [TestMethod]
        public void StoryPictureWithoutFileIsAnError()
        {
            StoryItem item = Item(_loader, 1, Pictures(Placeholder));
            _loader.Context.ErrorCatcher("Download", () => { _loader.DownloadStoryitem(item, "t"); });
            Assert.AreEqual("Download: Instagram returned no picture of <StoryItem 1825668768391764808>.", Errors);
            Assert.AreEqual("", Files);
        }

        [TestMethod]
        public void StoryItemWithoutAnyFileIsAnError()
        {
            StoryItem item = Item(_loader, 2, Pictures() + ",\"video_versions\":null");
            _loader.Context.ErrorCatcher("Download", () => { _loader.DownloadStoryitem(item, "t"); });
            StringAssert.Contains(Errors, "Download: Instagram returned no picture of");
            Assert.AreEqual("", Files);
        }

        [TestMethod]
        public void FilenamePatternUsesTheVideoWithoutCover()
        {
            Instaloader loader = NewLoader("{filename}");
            loader.DownloadStoryitem(Item(loader, 2, Pictures() + "," + Videos("https://x/vid.mp4")), "t");
            Assert.AreEqual("vid.json.xz vid.mp4", Files);
        }

        [TestMethod]
        public void PlaceholderBeforeAPictureIsSkipped()
        {
            _loader.DownloadStoryitem(Item(_loader, 1, Pictures(Placeholder, "https://x/1.jpg")), "t");
            Assert.AreEqual("T.jpg T.json.xz", Files);
            Assert.AreEqual("", Errors);
        }

        [TestMethod]
        public void PostVideoWithoutCoverIsSaved()
        {
            _loader.DownloadPost(PostOf(2, Pictures(Placeholder) + "," + Videos("https://x/1.mp4")), "t");
            Assert.AreEqual("T.json.xz T.mp4", Files);
            StringAssert.Contains(Errors, "Video thumbnail of <Post BlWFBJxhBtI>: Instagram returned no picture of");
        }

        [TestMethod]
        public void PostVideoWithoutFileIsAnError()
        {
            Post post = PostOf(2, Pictures("https://x/1.jpg") + ",\"video_versions\":[]");
            _loader.Context.ErrorCatcher("Download", () => { _loader.DownloadPost(post, "t"); });
            StringAssert.Contains(Errors, "Download: Instagram returned no file for");
            Assert.AreEqual("T.jpg", Files);
        }

        [TestMethod]
        public void CarouselItemsWithFilesAreSaved()
        {
            _loader.DownloadPost(PostOf(8, Pictures("https://x/1.jpg") + ",\"carousel_media\":[" +
                                           CarouselItem(1, Pictures("https://x/1.jpg")) + "," +
                                           CarouselItem(1, Pictures(Placeholder)) + "," +
                                           CarouselItem(2, Pictures(Placeholder) + "," + Videos("https://x/3.mp4")) + "," +
                                           CarouselItem(2, Pictures("https://x/4.jpg") + ",\"video_versions\":null") + "]"), "t");
            Assert.AreEqual("T.json.xz T_1.jpg T_3.mp4 T_4.jpg", Files);
            Assert.AreEqual("Instagram returned no picture of item 2 of <Post BlWFBJxhBtI>. | " +
                            "Instagram returned no video thumbnail of item 3 of <Post BlWFBJxhBtI>. | " +
                            "Instagram returned no video of item 4 of <Post BlWFBJxhBtI>.", Errors);
        }

        [TestMethod]
        public void CarouselWithoutAnyFileIsAnError()
        {
            Post post = PostOf(8, Pictures() + ",\"carousel_media\":[" + CarouselItem(1, Pictures()) + "]");
            _loader.Context.ErrorCatcher("Download", () => { _loader.DownloadPost(post, "t"); });
            StringAssert.Contains(Errors, "Download: Instagram returned no pictures or videos of <Post BlWFBJxhBtI>.");
            Assert.AreEqual("", Files);
        }

        [TestMethod]
        public void ProfilePictureWithoutFileIsAnError()
        {
            var profile = new Profile(_loader.Context, new JObject { { "id", "1" }, { "username", "u" }, { "profile_pic_url_hd", JValue.Null } });
            _loader.Context.ErrorCatcher("Download", () => { _loader.DownloadTitlePic(null, "u", "profile_pic", profile); });
            Assert.AreEqual("Download: Instagram returned no profile_pic for u.", Errors);
        }
    }
}
