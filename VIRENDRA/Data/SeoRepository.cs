using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    /// <summary>[SeoSetting] (Id = 1) and [SeoPage]. Read through Infrastructure.Seo (cached).</summary>
    public class SeoRepository
    {
        private readonly string _conn;

        public SeoRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        public SeoSetting GetSetting()
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<SeoSetting>("SELECT * FROM SeoSetting WHERE Id = 1") ?? new SeoSetting();
        }

        public List<SeoPage> GetPages()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<SeoPage>("SELECT * FROM SeoPage").ToList();
        }

        public void Save(SeoSetting s, IEnumerable<SeoPage> pages, int byUserId)
        {
            using (var c = new SqlConnection(_conn))
            {
                c.Open();
                using (var tx = c.BeginTransaction())
                {
                    c.Execute(@"
                        IF NOT EXISTS (SELECT 1 FROM SeoSetting WHERE Id = 1) INSERT INTO SeoSetting (Id) VALUES (1);
                        UPDATE SeoSetting SET
                            SiteUrl = @SiteUrl, AllowIndexing = @AllowIndexing, DefaultImage = @DefaultImage,
                            DefaultKeywords = @DefaultKeywords, GoogleVerification = @GoogleVerification,
                            BingVerification = @BingVerification, GoogleAnalyticsId = @GoogleAnalyticsId,
                            FacebookUrl = @FacebookUrl, InstagramUrl = @InstagramUrl, TwitterUrl = @TwitterUrl,
                            LinkedInUrl = @LinkedInUrl, YouTubeUrl = @YouTubeUrl,
                            UpdatedById = @By, UpdatedDate = GETDATE()
                        WHERE Id = 1",
                        new
                        {
                            s.SiteUrl, s.AllowIndexing, s.DefaultImage, s.DefaultKeywords, s.GoogleVerification,
                            s.BingVerification, s.GoogleAnalyticsId, s.FacebookUrl, s.InstagramUrl, s.TwitterUrl,
                            s.LinkedInUrl, s.YouTubeUrl, By = byUserId
                        }, tx);

                    foreach (SeoPage p in pages ?? Enumerable.Empty<SeoPage>())
                        c.Execute(@"
                            UPDATE SeoPage SET
                                Title = @Title, Description = @Description, Keywords = @Keywords, Image = @Image,
                                NoIndex = @NoIndex, InSitemap = @InSitemap, ChangeFreq = @ChangeFreq, Priority = @Priority,
                                UpdatedById = @By, UpdatedDate = GETDATE()
                            WHERE PageKey = @PageKey;
                            IF @@ROWCOUNT = 0
                                INSERT INTO SeoPage (PageKey, Title, Description, Keywords, Image, NoIndex, InSitemap,
                                                     ChangeFreq, Priority, UpdatedById, UpdatedDate)
                                VALUES (@PageKey, @Title, @Description, @Keywords, @Image, @NoIndex, @InSitemap,
                                        @ChangeFreq, @Priority, @By, GETDATE());",
                            new
                            {
                                p.PageKey, p.Title, p.Description, p.Keywords, p.Image, p.NoIndex, p.InSitemap,
                                p.ChangeFreq, p.Priority, By = byUserId
                            }, tx);

                    tx.Commit();
                }
            }
        }
    }
}
