using SmartStorage.Blazor.Authentication;
using SmartStorage.Blazor.Provider;
using SmartStorage.Blazor.Services.IServices;
using SmartStorage.Blazor.Utils.API;
using SmartStorage.Blazor.Utils.Variables;
using SmartStorage.Shared.VO;
using System.Net.Http.Json;

namespace SmartStorage.Blazor.Services
{
    public class AuthService : IAuthService
    {
        public const string BasePath = $"api/auth/v1";

        private readonly HttpClient http;
        private readonly AuthStateProvider authProvider;
        private readonly SessionExpiration session;
        private readonly VariablesExtensions app;

        public AuthService(HttpClient http, AuthStateProvider authProvider, SessionExpiration session, VariablesExtensions app)
        {
            this.http = http;
            this.authProvider = authProvider;
            this.session = session;
            this.app = app;
        }

        public async Task Login(UserVO user)
        {
            try
            {
                session.Reset();

                if (user == null)
                    throw new ArgumentNullException(nameof(user), message: "As credenciais do usuário são obrigatórias.");

                if (string.IsNullOrWhiteSpace(BasePath))
                    throw new ArgumentNullException(nameof(BasePath), message: "O parâmetro URL é obrigatório.");

                var responseSignIn = await http.PostAsJsonAsync($"{BasePath}/signin", user);

                if (responseSignIn.IsSuccessStatusCode)
                {
                    var token = await responseSignIn.Content.ReadFromJsonAsync<TokenVO>();

                    app.Clear();

                    await authProvider.Login(token.AccessToken, token.RefreshToken);
                }
                else
                {
                    var error = await responseSignIn.Content.ReadAsStringAsync();

                    throw new ApiException((int)responseSignIn.StatusCode, error);
                }
            }
            catch (Exception)
            {
                throw;
            }
        }

        public async Task Logout()
        {
            try
            {
                await http.PostAsync($"{BasePath}/revoke", null);
            }
            catch (Exception)
            {
                // Sair não depende da API: com o revoke fora do ar, o navegador fica sem os
                // tokens do mesmo jeito, e o refresh token vence no fim da sessão.
            }

            app.Clear();

            await authProvider.Logout();
        }

        public async Task<UserAccountVO> GetMyAccount()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(BasePath))
                    throw new ArgumentNullException(nameof(BasePath), message: "O parâmetro URL é obrigatório.");

                // Sem parâmetro: a API identifica o usuário pelo token.
                var response = await http.GetFromJsonAsync<UserAccountVO>($"{BasePath}/my-account");

                if (response is not null)
                {
                    return response;
                }
                else
                {
                    throw new ApiException(404, "Usuário logado não encontrado.");
                }
            }
            catch (Exception)
            {
                throw;
            }
        }

        public async Task<List<UserAccountVO>> GetUsers()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(BasePath))
                    throw new ArgumentNullException(nameof(BasePath), message: "O parâmetro URL é obrigatório.");

                return await http.GetFromJsonAsync<List<UserAccountVO>>($"{BasePath}");
            }
            catch (Exception)
            {
                throw;
            }
        }

        public async Task<UserAccountVO> GetUser(long userId)
        {
            try
            {
                if (userId == 0)
                    throw new ArgumentNullException(nameof(userId), message: "O ID do usuário é obrigatório.");

                if (string.IsNullOrWhiteSpace(BasePath))
                    throw new ArgumentNullException(nameof(BasePath), message: "O parâmetro URL é obrigatório.");

                var response = await http.GetFromJsonAsync<UserAccountVO>($"{BasePath}/{userId}");

                if (response is not null)
                {
                    return response;
                }
                else
                {
                    throw new ApiException(404, $"Usuário não encontrado com o ID:{userId}");
                }
            }
            catch (Exception)
            {
                throw;
            }
        }

        public async Task<AccountCredentialsVO> RegisterUser(AccountCredentialsVO account)
        {
            if (account is null)
                throw new ArgumentNullException(nameof(account), message: "Os dados do usuário são obrigatórios.");

            var response = await http.PostAsJsonAsync($"{BasePath}/create", account);

            return await response.ReadApiAsync<AccountCredentialsVO>();
        }

        public async Task<UserAccountVO> UpdateMyAccount(MyAccountUpdateVO data)
        {
            if (data is null)
                throw new ArgumentNullException(nameof(data), message: "Os dados da conta são obrigatórios.");

            var response = await http.PutAsJsonAsync($"{BasePath}/my-account", data);

            return await response.ReadApiAsync<UserAccountVO>();
        }

        public async Task<UserAccountVO> EditUser(long userId, UserUpdateVO data)
        {
            if (data is null)
                throw new ArgumentNullException(nameof(data), message: "Os dados do usuário são obrigatórios.");

            var response = await http.PostAsJsonAsync($"{BasePath}/update-credentials/{userId}", data);

            return await response.ReadApiAsync<UserAccountVO>();
        }

        public async Task<UserAccountVO> SetUserPassword(long userId, UserPasswordVO data)
        {
            if (data is null)
                throw new ArgumentNullException(nameof(data), message: "A nova senha é obrigatória.");

            var response = await http.PutAsJsonAsync($"{BasePath}/{userId}/password", data);

            return await response.ReadApiAsync<UserAccountVO>();
        }

        public async Task<UserAccountVO> SetUserActive(long userId, bool active)
        {
            var response = await http.PatchAsJsonAsync($"{BasePath}/{userId}/active", new UserActiveVO { Active = active });

            return await response.ReadApiAsync<UserAccountVO>();
        }

        public async Task DeleteUser(int userId)
        {
            try
            {
                if (userId == 0)
                    throw new ArgumentNullException(nameof(userId), message: "O ID do usuário é obrigatório.");

                if (string.IsNullOrWhiteSpace(BasePath))
                    throw new ArgumentNullException(nameof(BasePath), message: "O parâmetro URL é obrigatório.");

                var response = await http.DeleteAsync($"{BasePath}/{userId}");

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();

                    throw new ApiException((int)response.StatusCode, error);
                }
            }
            catch (Exception)
            {
                throw;
            }
        }

        // Os quatro abaixo são anônimos: respondem 204, e a recusa (link inválido, regra de senha,
        // limite de tentativas) chega como ApiException com o texto da API.
        public async Task ConfirmEmail(string token)
        {
            var response = await http.PostAsJsonAsync($"{BasePath}/confirm-email", new ConfirmEmailVO { Token = token });

            await response.EnsureApiSuccessAsync();
        }

        public async Task ResendConfirmation(string username)
        {
            var response = await http.PostAsJsonAsync($"{BasePath}/resend-confirmation", new ResendConfirmationVO { Username = username });

            await response.EnsureApiSuccessAsync();
        }

        public async Task ForgotPassword(string login)
        {
            var response = await http.PostAsJsonAsync($"{BasePath}/forgot-password", new ForgotPasswordVO { Login = login });

            await response.EnsureApiSuccessAsync();
        }

        public async Task ResetPassword(string token, string newPassword)
        {
            var response = await http.PostAsJsonAsync($"{BasePath}/reset-password", new ResetPasswordVO { Token = token, NewPassword = newPassword });

            await response.EnsureApiSuccessAsync();
        }
    }
}
