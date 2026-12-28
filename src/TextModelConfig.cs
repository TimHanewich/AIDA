namespace AIDA
{
    public class TextModelConfig
    {
        public string FoundryUrl {get; set;} = "";
        public string ModelName {get; set;} = "";
        public string? ApiKey {get; set;}
        public string? TenantID {get; set;}
        public string? ClientID {get; set;}
        public string? ClientSecret {get; set;}

        internal static TextModelConfig FromModel(ModelConnectionInfo model)
        {
            return new TextModelConfig
            {
                FoundryUrl = model.FoundryUrl,
                ModelName = model.ModelName,
                ApiKey = model.ApiKey,
                TenantID = model.TenantID,
                ClientID = model.ClientID,
                ClientSecret = model.ClientSecret
            };
        }

        internal ModelConnectionInfo ToModel()
        {
            return new ModelConnectionInfo(FoundryUrl, ModelName)
            {
                ApiKey = ApiKey,
                TenantID = TenantID,
                ClientID = ClientID,
                ClientSecret = ClientSecret
            };
        }

        internal bool Matches(ModelConnectionInfo model)
        {
            return ModelName == model.ModelName && NormalizeUrl(FoundryUrl) == NormalizeUrl(model.FoundryUrl);
        }

        internal string GetResourceName()
        {
            if (Uri.TryCreate(FoundryUrl, UriKind.Absolute, out Uri? uri) && uri.Host.Length > 0)
            {
                return uri.Host.Split('.')[0];
            }
            return "(unknown resource)";
        }

        private static string NormalizeUrl(string url)
        {
            if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
            {
                return uri.AbsoluteUri.TrimEnd('/');
            }
            return url.Trim().TrimEnd('/');
        }
    }
}
