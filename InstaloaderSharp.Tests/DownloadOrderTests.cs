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
    /// The order in which the parts of profiles are downloaded, answered by a local server in place of Instagram (no
    /// internet access needed).
    /// </summary>
    [TestClass]
    public class DownloadOrderTests
    {
        private const string PostsDocId = "29104886249145907";

        private static HttpListener _listener;
        private static string _base;
        private static readonly List<string> Requests = new List<string>();
        private static bool _postsFail;
        private string _directory;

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

        /// <summary>What was requested: the app's endpoint, or the query's doc_id.</summary>
        private static string Kind(HttpListenerRequest request, string body)
        {
            string path = request.Url.AbsolutePath;
            if (path.Contains("/feed/reels_media/"))
                return "stories";
            if (path.Contains("/highlights_tray/"))
                return "highlights";
            if (path == "/www.instagram.com/")
                return "home page";
            if (path.StartsWith("/x/"))
                return "story " + path.Substring(3);
            foreach (KeyValuePair<string, string> docId in new Dictionary<string, string>
                     {
                         { PostsDocId, "posts" }, { "28728438306809751", "reels" }, { "29133849526209643", "tagged" },
                         { "27937681195819736", "profile" }
                     })
                if (body.Contains("doc_id=" + docId.Key))
                    return docId.Value;
            return path;
        }

        private static string Answer(string kind, string body)
        {
            // The profile that the profile query asks for.
            bool other = body.Contains("25025321");
            const string empty = "{\"edges\":[],\"page_info\":{\"has_next_page\":false,\"end_cursor\":null}}";
            switch (kind)
            {
                case "home page":
                    return "<html><script>[\"DTSGInitialData\",[],{\"token\":\"dtsg\"}],[\"LSD\",[],{\"token\":\"lsd\"}]," +
                           "{\"IG_USER_EIMU\":\"17841\"}</script></html>";
                case "stories":
                    // A current story of both profiles.
                    return "{\"reels\":{" + Reel("25025320", "someuser", "a") + "," + Reel("25025321", "otheruser", "b") +
                           "},\"status\":\"ok\"}";
                case "highlights":
                    return "{\"tray\":[],\"status\":\"ok\"}";
                case "profile":
                    return other
                        ? "{\"data\":{\"user\":{\"pk\":\"25025321\",\"id\":\"25025321\",\"username\":\"otheruser\"," +
                          "\"is_private\":false,\"media_count\":0}},\"status\":\"ok\"}"
                        : "{\"data\":{\"user\":{\"pk\":\"25025320\",\"id\":\"25025320\",\"username\":\"someuser\"," +
                          "\"is_private\":false,\"media_count\":0}},\"status\":\"ok\"}";
                case "story a.jpg":
                case "story b.jpg":
                    return "jpeg";
                case "posts":
                    return _postsFail ? "{\"status\":\"fail\",\"message\":\"try again\"}"
                        : "{\"data\":{\"xdt_api__v1__feed__user_timeline_graphql_connection\":" + empty + "},\"status\":\"ok\"}";
                case "reels":
                    return "{\"data\":{\"fetch__XDTUserDict\":{\"clips_connection\":" + empty + "}},\"status\":\"ok\"}";
                case "tagged":
                    return "{\"data\":{\"xdt_api__v1__usertags__user_id__feed_connection\":" + empty + "},\"status\":\"ok\"}";
                default:
                    return "{\"status\":\"ok\"}";
            }
        }

        private static string Reel(string id, string username, string file)
        {
            string user = "{\"pk\":\"" + id + "\",\"username\":\"" + username + "\"}";
            return "\"" + id + "\":{\"id\":\"" + id + "\",\"latest_reel_media\":1531856698,\"user\":" + user + ",\"items\":[" +
                   "{\"pk\":\"18" + id + "\",\"taken_at\":1531856698,\"media_type\":1,\"user\":" + user + "," +
                   "\"image_versions2\":{\"candidates\":[{\"url\":\"https://x/" + file + ".jpg\"}]}}]}";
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
                string body;
                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    body = reader.ReadToEnd();
                string kind = Kind(ctx.Request, body);
                lock (Requests)
                    Requests.Add(kind);
                string answer = Answer(kind, body);
                ctx.Response.ContentType = kind.StartsWith("story") ? "image/jpeg"
                    : answer.StartsWith("<") ? "text/html" : "application/json";
                byte[] bytes = Encoding.UTF8.GetBytes(answer);
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.Close();
            }
        }

        [TestInitialize]
        public void Init()
        {
            lock (Requests)
                Requests.Clear();
            _postsFail = false;
            Session.SendToForTests = url => _base + url.Substring("https://".Length);
            _directory = Path.Combine(Path.GetTempPath(), "igsharp_" + Guid.NewGuid().ToString("N"));
        }

        [TestCleanup]
        public void Cleanup()
        {
            Session.SendToForTests = null;
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        private Instaloader Download()
        {
            var loader = new Instaloader(sleep: false, quiet: true, maxConnectionAttempts: 1,
                                         dirnamePattern: _directory.Replace('\\', '/') + "/{target}", saveMetadata: false);
            loader.Context.UpdateCookies(new[]
            {
                new KeyValuePair<string, string>("sessionid", "1234%3Aabc%3A1"),
                new KeyValuePair<string, string>("ds_user_id", "1234"),
                new KeyValuePair<string, string>("csrftoken", "token")
            });
            loader.Context.Username = "me";
            Func<string, string, Profile> profile = (id, username) => new Profile(loader.Context, PyJson.Loads(
                "{\"id\":\"" + id + "\",\"username\":\"" + username + "\",\"is_private\":false,\"followed_by_viewer\":false}").AsObject());
            loader.DownloadProfiles(new List<Profile> { profile("25025320", "someuser"), profile("25025321", "otheruser") },
                                    profilePic: false, posts: true, tagged: true, highlights: true, stories: true, reels: true);
            return loader;
        }

        /// <summary>The parts in the order they were requested.</summary>
        private static List<string> Parts()
        {
            lock (Requests)
                return Requests.Where(r => r != "home page" && r != "profile").ToList();
        }

        /// <summary>For each profile highlights, posts, reels and tagged posts, then the stories of both, with one request.</summary>
        private static readonly string[] Order =
        {
            "highlights", "posts", "reels", "tagged",
            "highlights", "posts", "reels", "tagged",
            "stories", "story a.jpg", "story b.jpg"
        };

        [TestMethod]
        public void HighlightsPostsReelsTaggedForEachProfileThenStories()
        {
            Instaloader loader = Download();
            CollectionAssert.AreEqual(Order, Parts(), string.Join(", ", Requests));
            Assert.AreEqual(0, loader.Context.ErrorLog.Count, string.Join(" | ", loader.Context.ErrorLog));
        }

        [TestMethod]
        public void FailedPostsDoNotStopTheReelsAndTaggedPosts()
        {
            _postsFail = true;
            Instaloader loader = Download();
            CollectionAssert.AreEqual(Order, Parts(), string.Join(", ", Requests));
            Assert.AreEqual(2, loader.Context.ErrorLog.Count, string.Join(" | ", loader.Context.ErrorLog));
            StringAssert.StartsWith(loader.Context.ErrorLog[0], "Download posts of someuser: ");
        }
    }
}
