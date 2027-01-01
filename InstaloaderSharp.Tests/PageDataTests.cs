using System;
using System.Collections.Generic;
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
    /// Posts and profiles loaded from their pages when not logged in, the login check and the own profile (the changes
    /// of Instaloader 4.16.1 and 4.16.2), answered by a local server in place of Instagram (no internet access needed).
    /// </summary>
    [TestClass]
    public class PageDataTests
    {
        private const string HomePage = "/www.instagram.com/";
        private const string CurrentUser = "/i.instagram.com/api/v1/accounts/current_user/";
        private const string LoggedInHome =
            "<html><script>[\"DTSGInitialData\",[],{\"token\":\"dtsg\"}],[\"LSD\",[],{\"token\":\"lsdtoken\"}]," +
            "{\"IG_USER_EIMU\":\"17841\"}</script></html>";
        private const string LoggedOutHome = "<html><script>[\"LSD\",[],{\"token\":\"lsdtoken\"}]</script></html>";
        private const string ProfileAnswer =
            "{\"data\":{\"user\":{\"pk\":\"1234\",\"id\":\"1234\",\"username\":\"someuser\",\"is_private\":false," +
            "\"external_url\":\"https://x/\"}},\"status\":\"ok\"}";

        private static HttpListener _listener;
        private static string _base;
        private static readonly List<string> Requests = new List<string>();

        /// <summary>The Sec-Fetch-Dest, -Mode and -Site headers of each request.</summary>
        private static readonly List<string> SecFetch = new List<string>();
        private static Func<string, HttpListenerResponse, string> _answer;

        /// <summary>If set, answers the requests instead of _answer.</summary>
        private static Func<HttpListenerRequest, string> _answerRequest;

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
                {
                    Requests.Add(path);
                    SecFetch.Add(string.Join(" ", new[] { "Dest", "Mode", "Site" }.Select(h => ctx.Request.Headers["Sec-Fetch-" + h])));
                }
                string body = (_answerRequest != null ? _answerRequest(ctx.Request) : _answer(path, ctx.Response)) ?? "";
                ctx.Response.ContentType = body.StartsWith("<") ? "text/html" : "application/json";
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.Close();
            }
        }

        [TestInitialize]
        public void SendToLocalServer()
        {
            lock (Requests)
            {
                Requests.Clear();
                SecFetch.Clear();
            }
            _answerRequest = null;
            Session.SendToForTests = url => _base + url.Substring("https://".Length);
        }

        [TestCleanup]
        public void SendToInstagram()
        {
            Session.SendToForTests = null;
        }

        private static void AssertRequests(params string[] expected)
        {
            lock (Requests)
                CollectionAssert.AreEqual(expected, Requests, string.Join(", ", Requests));
        }

        private static InstaloaderContext LoggedOut()
        {
            return new InstaloaderContext(sleep: false, quiet: true, maxConnectionAttempts: 1);
        }

        private static InstaloaderContext WithSessionCookies(bool iphoneSupport = true, int maxConnectionAttempts = 1)
        {
            var context = new InstaloaderContext(sleep: false, quiet: true, maxConnectionAttempts: maxConnectionAttempts,
                                                 iphoneSupport: iphoneSupport);
            context.UpdateCookies(new[]
            {
                new KeyValuePair<string, string>("sessionid", "1234%3Aabc%3A1"),
                new KeyValuePair<string, string>("ds_user_id", "1234"),
                new KeyValuePair<string, string>("csrftoken", "token")
            });
            return context;
        }

        /// <summary>A page that embeds the results of queries.</summary>
        private static string Page(params string[] results)
        {
            return "<html>" + string.Concat(results.Select(r =>
                "<script type=\"application/json\" data-sjs>{\"require\":[[\"x\",\"next\",[],[\"adp\",{\"__bbox\":{\"result\":{\"data\":" +
                r + "}}}]]]}</script>")) + "</html>";
        }

        private static string ProfilePage(bool isPrivate = false)
        {
            return Page(
                "{\"xig_user_by_username\":{\"pk\":\"25025320\",\"username\":\"someuser\",\"is_private\":" +
                (isPrivate ? "true" : "false") + ",\"full_name\":\"Some User\",\"follower_count\":7," +
                "\"following_count\":3,\"all_media_count\":null,\"biography\":\"bio\",\"profile_pic_url\":\"https://x/p.jpg\"}}",
                "{\"xig_user_by_username\":{\"pk\":\"25025320\",\"id\":\"17841400039600391\"," +
                "\"polaris_ordered_timeline_connection\":{\"edges\":[{\"node\":{\"code\":\"BlWFBJxhBtI\"}}]," +
                "\"page_info\":{\"has_next_page\":false,\"end_cursor\":null}}}}");
        }

        private static string PostPage(string media)
        {
            return Page("{\"xig_polaris_media\":{\"pk\":\"1825668768391764808\",\"if_not_gated_logged_out\":" + media + "}}");
        }

        private const string Media =
            "{\"pk\":\"1825668768391764808\",\"id\":\"POLARIS_1825668768391764808\",\"code\":\"BlWFBJxhBtI\"," +
            "\"media_type\":1,\"taken_at\":1531856698,\"like_count\":1,\"comment_count\":2," +
            "\"caption\":{\"text\":\"hello\"},\"location\":null," +
            "\"image_versions2\":{\"candidates\":[{\"url\":\"https://x/1.jpg\"}]}," +
            "\"user\":{\"pk\":\"25025320\",\"id\":\"17841400039600391\",\"username\":\"someuser\"," +
            "\"polaris_ordered_timeline_connection\":{\"edges\":[]}}}";

        [TestMethod]
        public void LoggedOutPostIsLoadedFromItsPage()
        {
            // Instagram rejects the post details query for logged-out visitors (error 1675004).
            _answer = (path, response) => PostPage(Media);
            Post post = Post.FromShortcode(LoggedOut(), "BlWFBJxhBtI");
            Assert.AreEqual("GraphImage", post.Typename);
            Assert.AreEqual(1825668768391764808L, post.Mediaid);
            Assert.AreEqual("https://x/1.jpg", post.Url);
            Assert.AreEqual("hello", post.Caption);
            Assert.AreEqual("someuser", post.OwnerUsername);
            Assert.AreEqual(25025320L, post.OwnerId);
            Assert.IsFalse(PyJson.Dumps(post.AsDict()).Contains("polaris_ordered_timeline_connection"));
            AssertRequests("/www.instagram.com/p/BlWFBJxhBtI/");
        }

        [TestMethod]
        public void LoggedOutGatedPostRequiresLogin()
        {
            _answer = (path, response) => PostPage("null");
            try
            {
                Post.FromShortcode(LoggedOut(), "BlWFBJxhBtI");
                Assert.Fail("LoginRequiredException expected");
            }
            catch (LoginRequiredException err)
            {
                Assert.AreEqual("Login required to access post BlWFBJxhBtI.", err.Message);
            }
        }

        [TestMethod]
        public void LoggedOutPageWithoutPostNamesThePost()
        {
            _answer = (path, response) => Page("{\"xig_polaris_media\":null}");
            try
            {
                Post.FromShortcode(LoggedOut(), "BlWFBJxhBtI");
                Assert.Fail("BadResponseException expected");
            }
            catch (BadResponseException err)
            {
                StringAssert.Contains(err.Message, "BlWFBJxhBtI");
            }
        }

        [TestMethod]
        public void LoggedOutProfileAndItsFirstPostsTakeOnePage()
        {
            _answer = (path, response) => path == "/www.instagram.com/someuser/" ? ProfilePage() : PostPage(Media);
            Profile profile = Profile.FromUsername(LoggedOut(), "SomeUser");
            Assert.AreEqual(25025320L, profile.Userid);
            Assert.AreEqual(7L, profile.Followers);
            Assert.IsFalse(profile.AsDict().ContainsKey("polaris_ordered_timeline_connection"));
            Assert.AreEqual("BlWFBJxhBtI", profile.GetPosts().Single().Shortcode);
            AssertRequests("/www.instagram.com/someuser/", "/www.instagram.com/p/BlWFBJxhBtI/");
        }

        [TestMethod]
        public void LoggedOutProfileMetadataComesFromItsPage()
        {
            _answer = (path, response) => ProfilePage();
            var profile = new Profile(LoggedOut(), new JObject { { "id", "25025320" }, { "username", "someuser" } });
            Assert.AreEqual("bio", profile.Biography);
            Assert.AreEqual(3L, profile.Followees);
            Assert.AreEqual(25025320L, profile.Userid);
            AssertRequests("/www.instagram.com/someuser/");
        }

        [TestMethod]
        [ExpectedException(typeof(ProfileNotExistsException))]
        public void LoggedOutProfileWithoutPageDataDoesNotExist()
        {
            _answer = (path, response) => Page("{\"xig_user_by_username\":null}");
            string bio = new Profile(LoggedOut(), new JObject { { "id", "1" }, { "username", "someuser" } }).Biography;
        }

        [TestMethod]
        [ExpectedException(typeof(LoginRequiredException))]
        public void LoggedOutPrivateProfilePostsRequireLogin()
        {
            _answer = (path, response) => ProfilePage(isPrivate: true);
            Profile.FromUsername(LoggedOut(), "someuser").GetPosts();
        }

        [TestMethod]
        public void LoggedOutProfileFieldsThatRequireLogin()
        {
            _answer = (path, response) => ProfilePage();
            Profile profile = Profile.FromUsername(LoggedOut(), "someuser");
            foreach (Func<object> field in new Func<object>[]
                     { () => profile.ExternalUrl, () => profile.IsBusinessAccount, () => profile.BusinessCategoryName })
            {
                try
                {
                    field();
                    Assert.Fail("LoginRequiredException expected");
                }
                catch (LoginRequiredException)
                {
                }
            }
            AssertRequests("/www.instagram.com/someuser/");
            // As loaded from a file that was saved when logged in.
            var saved = new Profile(LoggedOut(), new JObject { { "id", "1" }, { "username", "u" }, { "external_url", "https://x/" } });
            Assert.AreEqual("https://x/", saved.ExternalUrl);
        }

        [TestMethod]
        public void OwnProfileIsLoadedByTheSessionsUserId()
        {
            _answer = (path, response) => path == HomePage ? LoggedInHome : ProfileAnswer;
            InstaloaderContext context = WithSessionCookies();
            context.Username = "someuser";
            Assert.AreEqual("someuser", Profile.OwnProfile(context).Username);
            AssertRequests(HomePage, "/www.instagram.com/api/graphql");
        }

        private const string SavedPosts = "/i.instagram.com/api/v1/feed/saved/posts/";

        private static string SavedItem(string code, string extra = "\"has_liked\":false,\"like_count\":1,")
        {
            return "{\"media\":{\"pk\":\"1825668768391764808\",\"code\":\"" + code + "\",\"media_type\":1,\"taken_at\":1531856698," +
                   extra + "\"image_versions2\":{\"candidates\":[{\"url\":\"https://x/" + code + ".jpg\"}]}," +
                   "\"user\":{\"pk\":\"25025320\",\"username\":\"otheruser\",\"is_private\":false,\"full_name\":\"O\"," +
                   "\"profile_pic_url\":\"https://x/p.jpg\"}}}";
        }

        private static string SavedPage(string items, string nextMaxId, bool? more = null)
        {
            return "{\"items\":[" + items + "],\"num_results\":1,\"more_available\":" + ((more ?? nextMaxId != null) ? "true" : "false") +
                   (nextMaxId != null ? ",\"next_max_id\":\"" + nextMaxId + "\"" : "") + ",\"status\":\"ok\"}";
        }

        /// <summary>The pages of the saved posts by their cursor, "" for the first page.</summary>
        private static void AnswerSavedPages(Dictionary<string, string> pages)
        {
            _answerRequest = request => pages[request.QueryString["max_id"] ?? ""];
            _answer = (path, response) => "{}";
        }

        private static Profile OwnProfileOf(InstaloaderContext context)
        {
            context.Username = "someuser";
            return new Profile(context, new JObject { { "id", "1234" }, { "username", "someuser" } });
        }

        [TestMethod]
        public void SavedPostsComeFromTheApp()
        {
            AnswerSavedPages(new Dictionary<string, string>
            {
                { "", SavedPage(SavedItem("AAA") + "," + SavedItem("BBB"), "c1") },
                { "c1", SavedPage("", "c2") }, // an empty page must not end the list
                { "c2", SavedPage(SavedItem("CCC"), null) }
            });
            InstaloaderContext context = WithSessionCookies();
            List<Post> posts = OwnProfileOf(context).GetSavedPosts().ToList();
            CollectionAssert.AreEqual(new[] { "AAA", "BBB", "CCC" }, posts.Select(p => p.Shortcode).ToList());
            Assert.AreEqual("https://x/CCC.jpg", posts[2].Url);
            Assert.AreEqual("otheruser", posts[2].OwnerUsername);
            AssertRequests(SavedPosts, SavedPosts, SavedPosts);
            Assert.AreEqual(0, context.ErrorLog.Count, string.Join(" | ", context.ErrorLog));
        }

        [TestMethod]
        public void SavedPostsAreEmpty()
        {
            AnswerSavedPages(new Dictionary<string, string> { { "", "{\"num_results\":0,\"more_available\":false,\"status\":\"ok\"}" } });
            Assert.AreEqual(0, OwnProfileOf(WithSessionCookies()).GetSavedPosts().Count());
            AssertRequests(SavedPosts);
        }

        [TestMethod]
        public void SavedPostsResume()
        {
            AnswerSavedPages(new Dictionary<string, string>
            {
                { "", SavedPage(SavedItem("AAA") + "," + SavedItem("BBB"), "c1") },
                { "c1", SavedPage(SavedItem("CCC"), null) }
            });
            NodeIterator<Post> interrupted = OwnProfileOf(WithSessionCookies()).GetSavedPosts();
            Assert.IsTrue(interrupted.MoveNext() && interrupted.MoveNext());
            FrozenNodeIterator frozen = FrozenNodeIterator.FromDict(
                PyJson.Loads(PyJson.Dumps(interrupted.Freeze().AsDict())).AsObject());
            NodeIterator<Post> resumed = OwnProfileOf(WithSessionCookies()).GetSavedPosts();
            Assert.AreEqual(interrupted.Magic, resumed.Magic);
            resumed.Thaw(frozen);
            // The item at which it was interrupted is repeated.
            CollectionAssert.AreEqual(new[] { "BBB", "CCC" }, resumed.Select(p => p.Shortcode).ToList());
        }

        [TestMethod]
        public void SavedPostsThatCannotBeListedAreReported()
        {
            foreach (string page in new[]
                     {
                         SavedPage(SavedItem("AAA") + ",{\"other\":{}}", null), // an item that is not a post
                         SavedPage(SavedItem("AAA"), null, more: true) // no cursor
                     })
            {
                AnswerSavedPages(new Dictionary<string, string> { { "", page } });
                InstaloaderContext context = WithSessionCookies();
                Assert.AreEqual("AAA", OwnProfileOf(context).GetSavedPosts().Single().Shortcode);
                Assert.AreEqual(1, context.ErrorLog.Count, page);
            }
            // The cursor of the page itself would repeat the page forever.
            AnswerSavedPages(new Dictionary<string, string>
            {
                { "", SavedPage(SavedItem("AAA"), "c1") }, { "c1", SavedPage(SavedItem("BBB"), "c1") }
            });
            InstaloaderContext repeating = WithSessionCookies();
            Assert.AreEqual(2, OwnProfileOf(repeating).GetSavedPosts().Count());
            Assert.AreEqual(1, repeating.ErrorLog.Count);
        }

        private static void AnswerSavedItemAndItsDetails(string item)
        {
            _answerRequest = request => request.Url.AbsolutePath == SavedPosts ? SavedPage(item, null)
                : request.Url.AbsolutePath == HomePage ? LoggedInHome
                : "{\"data\":{\"xdt_api__v1__media__shortcode__web_info\":{\"items\":[" + Media + "]}},\"status\":\"ok\"}";
        }

        [TestMethod]
        public void SavedPostWithoutLikesIsListedWithoutItsDetails()
        {
            // As saved ads: has_liked and like_count are looked up in the post details only when they are needed.
            AnswerSavedItemAndItsDetails(SavedItem("BlWFBJxhBtI", ""));
            Post post = OwnProfileOf(WithSessionCookies()).GetSavedPosts().Single();
            Assert.AreEqual("https://x/BlWFBJxhBtI.jpg", post.Url);
            Assert.AreEqual("otheruser", post.OwnerUsername);
            AssertRequests(SavedPosts);
            Assert.AreEqual(1L, post.Likes);
            AssertRequests(SavedPosts, HomePage, ApiGraphql);
        }

        [TestMethod]
        public void SavedPostWithoutUserTakesItsOwnerFromTheDetails()
        {
            string item = SavedItem("BlWFBJxhBtI");
            item = item.Substring(0, item.IndexOf(",\"user\"", StringComparison.Ordinal)) + "}}";
            AnswerSavedItemAndItsDetails(item);
            Post post = OwnProfileOf(WithSessionCookies()).GetSavedPosts().Single();
            AssertRequests(SavedPosts);
            Assert.AreEqual("someuser", post.OwnerUsername);
            AssertRequests(SavedPosts, HomePage, ApiGraphql);
        }

        [TestMethod]
        public void SavedPostWithIncompleteUserIsLoadedFromItsDetails()
        {
            AnswerSavedItemAndItsDetails(SavedItem("BlWFBJxhBtI").Replace("\"is_private\":false,", ""));
            Assert.AreEqual("hello", OwnProfileOf(WithSessionCookies()).GetSavedPosts().Single().Caption);
            AssertRequests(SavedPosts, HomePage, ApiGraphql);
        }

        private const string WebSavedPosts = "/www.instagram.com/api/v1/feed/saved/posts/";

        [TestMethod]
        public void SavedPostsFallBackToTheWebList()
        {
            _answer = (path, response) =>
            {
                if (path == WebSavedPosts)
                    return SavedPage(SavedItem("AAA"), null);
                response.StatusCode = 404;
                return "{}";
            };
            InstaloaderContext context = WithSessionCookies();
            Assert.AreEqual("AAA", OwnProfileOf(context).GetSavedPosts().Single().Shortcode);
            AssertRequests(SavedPosts, WebSavedPosts);
            Assert.AreEqual(1, context.ErrorLog.Count);
        }

        [TestMethod]
        public void SavedPostsWithoutAppComeFromTheWebList()
        {
            AnswerSavedPages(new Dictionary<string, string>
            {
                { "", SavedPage(SavedItem("AAA"), "c1") }, { "c1", SavedPage(SavedItem("BBB"), null) }
            });
            List<Post> posts = OwnProfileOf(WithSessionCookies(iphoneSupport: false)).GetSavedPosts().ToList();
            CollectionAssert.AreEqual(new[] { "AAA", "BBB" }, posts.Select(p => p.Shortcode).ToList());
            Assert.AreEqual("https://x/BBB.jpg", posts[1].Url);
            AssertRequests(WebSavedPosts, WebSavedPosts);
            CollectionAssert.AreEqual(new[] { "empty cors same-origin", "empty cors same-origin" }, SecFetch);
        }

        private const string AppLikers = "/i.instagram.com/api/v1/media/1825668768391764808/likers/";
        private const string WebLikers = "/www.instagram.com/api/v1/media/1825668768391764808/likers/";

        /// <summary>A post with the given number of likes, whose details are known.</summary>
        private static Post LikedPost(InstaloaderContext context, int likes = 2)
        {
            context.Username = "someuser";
            return new Post(context, new JObject
            {
                { "shortcode", "BlWFBJxhBtI" }, { "id", "1825668768391764808" },
                { "edge_media_preview_like", new JObject { { "count", likes } } }
            });
        }

        [TestMethod]
        public void LikesComeFromTheApp()
        {
            _answer = (path, response) =>
                "{\"users\":[{\"pk\":5,\"username\":\"a\"},{\"pk\":\"6\",\"id\":\"6\",\"username\":\"b\"}],\"status\":\"ok\"}";
            InstaloaderContext context = WithSessionCookies();
            List<Profile> likes = LikedPost(context).GetLikes().ToList();
            CollectionAssert.AreEqual(new[] { "a", "b" }, likes.Select(p => p.Username).ToList());
            CollectionAssert.AreEqual(new[] { 5L, 6L }, likes.Select(p => p.Userid).ToList());
            AssertRequests(AppLikers);
            Assert.AreEqual(0, context.ErrorLog.Count);
        }

        [TestMethod]
        public void LikesFallBackToTheWebsite()
        {
            _answer = (path, response) =>
            {
                if (path == AppLikers)
                    response.StatusCode = 404;
                return "{\"users\":[{\"pk\":\"5\",\"username\":\"a\"}],\"status\":\"ok\"}";
            };
            InstaloaderContext context = WithSessionCookies();
            Assert.AreEqual("a", LikedPost(context).GetLikes().Single().Username);
            AssertRequests(AppLikers, WebLikers);
            Assert.AreEqual(1, context.ErrorLog.Count);

            lock (Requests)
                Requests.Clear();
            Assert.AreEqual("a", LikedPost(WithSessionCookies(iphoneSupport: false)).GetLikes().Single().Username);
            AssertRequests(WebLikers);
        }

        [TestMethod]
        public void NoLikesTakeNoRequest()
        {
            _answer = (path, response) => "{}";
            Assert.AreEqual(0, LikedPost(WithSessionCookies(), likes: 0).GetLikes().Count());
            AssertRequests();
        }

        [TestMethod]
        [ExpectedException(typeof(BadResponseException))]
        public void LikesWithoutUsersAreAnError()
        {
            _answer = (path, response) => "{\"status\":\"ok\"}";
            LikedPost(WithSessionCookies()).GetLikes().Count();
        }

        [TestMethod]
        public void WebRequestsToTheApiIdentifyAsScriptRequests()
        {
            // Without these headers, Instagram answers api/v1 with a web page.
            _answer = (path, response) => path == HomePage ? LoggedInHome : path == ApiGraphql ? ProfileAnswer
                : "{\"users\":[{\"pk\":\"5\",\"username\":\"followee\"}],\"status\":\"ok\"}";
            InstaloaderContext context = WithSessionCookies();
            context.Username = "someuser";
            var profile = new Profile(context, new JObject { { "id", "1234" }, { "username", "someuser" } });
            Assert.AreEqual("followee", profile.GetFollowees().Single().Username);
            AssertRequests(HomePage, ApiGraphql, "/www.instagram.com/api/v1/friendships/1234/following/");
            CollectionAssert.AreEqual(new[] { "document navigate none", "empty cors same-origin", "empty cors same-origin" }, SecFetch);
        }

        [TestMethod]
        public void DownloadingSavedPostsDoesNotLoadTheOwnProfile()
        {
            AnswerSavedPages(new Dictionary<string, string> { { "", SavedPage(SavedItem("AAA"), null) } });
            var loader = new Instaloader(sleep: false, quiet: true, maxConnectionAttempts: 1);
            loader.Context.UpdateCookies(new[]
            {
                new KeyValuePair<string, string>("sessionid", "1234%3Aabc%3A1"),
                new KeyValuePair<string, string>("ds_user_id", "1234"),
                new KeyValuePair<string, string>("csrftoken", "token")
            });
            loader.Context.Username = "someuser";
            var seen = new List<string>();
            loader.DownloadSavedPosts(postFilter: post =>
            {
                seen.Add(post.Shortcode);
                return false;
            });
            CollectionAssert.AreEqual(new[] { "AAA" }, seen);
            AssertRequests(SavedPosts);
        }

        private const string GraphqlQuery = "/www.instagram.com/graphql/query";
        private const string ApiGraphql = "/www.instagram.com/api/graphql";
        private const string ReelsAnswer =
            "{\"data\":{\"fetch__XDTUserDict\":{\"clips_connection\":{\"edges\":[],\"page_info\":{\"has_next_page\":false}}}}}";

        /// <summary>Redirects the given endpoints to the home page, as Instagram has for some accounts.</summary>
        private static void RedirectToHomePage(params string[] redirected)
        {
            _answer = (path, response) =>
            {
                if (path == HomePage)
                    return LoggedInHome;
                if (redirected.Contains(path))
                {
                    response.StatusCode = 302;
                    response.RedirectLocation = "https://www.instagram.com/";
                    return "";
                }
                return path == ApiGraphql && redirected.Length == 0
                    ? "{\"data\":{\"xdt_api__v1__media__shortcode__web_info\":{\"items\":[" + Media + "]}}}"
                    : ReelsAnswer;
            };
        }

        [TestMethod]
        public void PostDetailsAreQueriedThroughApiGraphql()
        {
            RedirectToHomePage();
            InstaloaderContext context = WithSessionCookies();
            context.Username = "someuser";
            Assert.AreEqual("hello", Post.FromShortcode(context, "BlWFBJxhBtI").Caption);
            AssertRequests(HomePage, ApiGraphql);
        }

        [TestMethod]
        public void QueryRedirectedToTheHomePageIsSentToApiGraphql()
        {
            RedirectToHomePage(GraphqlQuery);
            InstaloaderContext context = WithSessionCookies();
            context.Username = "someuser";
            JObject answer = context.DocIdGraphqlQuery(Profile.ReelsDocId, Profile.ReelsQueryVariables("25025320"));
            Assert.IsNotNull(Profile.ReelsConnection(answer));
            // The tokens, the query, the redirect to the home page, and the query to api/graphql.
            AssertRequests(HomePage, GraphqlQuery, HomePage, ApiGraphql);
        }

        [TestMethod]
        public void QueryRedirectedToTheHomePageIsNotRetried()
        {
            RedirectToHomePage(GraphqlQuery, ApiGraphql);
            InstaloaderContext context = WithSessionCookies(maxConnectionAttempts: 3);
            context.Username = "someuser";
            try
            {
                context.DocIdGraphqlQuery(Profile.ReelsDocId, Profile.ReelsQueryVariables("25025320"));
                Assert.Fail("QueryRedirectedToHomePageException expected");
            }
            catch (QueryRedirectedToHomePageException err)
            {
                StringAssert.StartsWith(err.Message, "Instagram redirected https://www.instagram.com/api/graphql to its home page");
            }
            AssertRequests(HomePage, GraphqlQuery, HomePage, ApiGraphql, HomePage);
        }

        [TestMethod]
        public void ReelsStopAtTheRedirectAndCanBeResumed()
        {
            // The profile and the list are loaded; the first reel is loaded by its post details, which are redirected.
            int apiQueries = 0;
            _answer = (path, response) =>
            {
                if (path == HomePage)
                    return LoggedInHome;
                if (path == ApiGraphql && ++apiQueries == 1)
                    return "{\"data\":{\"user\":{\"pk\":\"25025320\",\"id\":\"25025320\",\"username\":\"someuser\"," +
                           "\"is_private\":false}}}";
                if (path == GraphqlQuery)
                    return "{\"data\":{\"fetch__XDTUserDict\":{\"clips_connection\":{\"edges\":[{\"node\":{\"media\":" +
                           "{\"code\":\"BlWFBJxhBtI\"}}}],\"page_info\":{\"has_next_page\":false}}}}}";
                response.StatusCode = 302;
                response.RedirectLocation = "https://www.instagram.com/";
                return "";
            };
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "igsharp_" + Guid.NewGuid().ToString("N"));
            try
            {
                var loader = new Instaloader(sleep: false, quiet: true, maxConnectionAttempts: 3,
                                             dirnamePattern: directory.Replace('\\', '/'));
                loader.Context.UpdateCookies(new[]
                {
                    new KeyValuePair<string, string>("sessionid", "1234%3Aabc%3A1"),
                    new KeyValuePair<string, string>("ds_user_id", "1234"),
                    new KeyValuePair<string, string>("csrftoken", "token")
                });
                loader.Context.Username = "me";
                var profile = new Profile(loader.Context, new JObject { { "id", "25025320" }, { "username", "someuser" } });
                loader.Context.ErrorCatcher("Download reels of someuser", () => loader.DownloadReels(profile));
                Assert.AreEqual(1, loader.Context.ErrorLog.Count, string.Join(" | ", loader.Context.ErrorLog));
                StringAssert.StartsWith(loader.Context.ErrorLog[0], "Download reels of someuser: Instagram redirected");
                // Not retried: the profile, the list, and the post details once.
                AssertRequests(HomePage, ApiGraphql, GraphqlQuery, ApiGraphql, HomePage);
                string[] files = System.IO.Directory.GetFiles(directory, "*", System.IO.SearchOption.AllDirectories);
                Assert.AreEqual(1, files.Count(f => System.IO.Path.GetFileName(f).Contains("iterator_")),
                                "resume information: " + string.Join(", ", files));
            }
            finally
            {
                if (System.IO.Directory.Exists(directory))
                    System.IO.Directory.Delete(directory, true);
            }
        }

        [TestMethod]
        public void LoginCheckTakesOneRequest()
        {
            _answer = (path, response) => "{\"user\":{\"username\":\"someuser\"},\"status\":\"ok\"}";
            Assert.AreEqual("someuser", WithSessionCookies().TestLogin());
            AssertRequests(CurrentUser);
        }

        [TestMethod]
        public void LoginCheckWithoutAppUsesTheProfileQuery()
        {
            _answer = (path, response) => path == HomePage ? LoggedInHome : ProfileAnswer;
            Assert.AreEqual("someuser", WithSessionCookies(iphoneSupport: false).TestLogin());
            AssertRequests(HomePage, "/www.instagram.com/api/graphql");
        }

        [TestMethod]
        public void LoginCheckOfALoggedOutSession()
        {
            _answer = (path, response) => LoggedOutHome;
            Assert.IsNull(WithSessionCookies(iphoneSupport: false).TestLogin());
            AssertRequests(HomePage);
        }

        [TestMethod]
        public void LoginCheckWithoutSessionTakesNoRequest()
        {
            _answer = (path, response) => "{}";
            Assert.IsNull(LoggedOut().TestLogin());
            AssertRequests();
        }

        [TestMethod]
        public void LoginCheckWithoutAppRedirectedToVerificationFailsWithAdvice()
        {
            _answer = (path, response) =>
            {
                response.StatusCode = 302;
                response.RedirectLocation = "https://www.instagram.com/challenge/?next=x";
                return "";
            };
            try
            {
                WithSessionCookies(iphoneSupport: false).TestLogin();
                Assert.Fail("LoginException expected");
            }
            catch (LoginException err)
            {
                StringAssert.Contains(err.Message, "complete the verification");
            }
            AssertRequests(HomePage);
        }

        [TestMethod]
        public void LoginCheckOfASuspendedAccountReportsIt()
        {
            // Instagram redirects every request of a suspended account to its home page, and the home page to itself.
            _answer = (path, response) =>
            {
                response.StatusCode = 302;
                response.RedirectLocation = "https://www.instagram.com/";
                return "";
            };
            InstaloaderContext context = WithSessionCookies();
            Assert.IsNull(context.TestLogin());
            Assert.IsTrue(context.ErrorLog.Any(e => e.Contains("The account may be suspended")),
                          string.Join(" | ", context.ErrorLog));
        }
    }
}
