using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using System.Net.Mail;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder=WebApplication.CreateBuilder(args);
var state=Path.GetFullPath(builder.Configuration["Asono:DataDirectory"]??Path.Combine(builder.Environment.ContentRootPath,"LocalData"));
Directory.CreateDirectory(state);
var dbPath=Path.Combine(state,"asono.sqlite3");
var postgres=builder.Configuration.GetConnectionString("Postgres");
builder.Services.AddScoped<Database>(_=>Database.Open(dbPath,postgres));
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(state,"keys"))).SetApplicationName("A-SONO");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o=>{
    o.Cookie.Name="asono.session"; o.Cookie.HttpOnly=true; o.Cookie.SameSite=SameSiteMode.Strict;
    o.Cookie.SecurePolicy=CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan=TimeSpan.FromHours(8);
    o.Events.OnRedirectToLogin=ctx=>{ctx.Response.StatusCode=401;return Task.CompletedTask;};
    o.Events.OnRedirectToAccessDenied=ctx=>{ctx.Response.StatusCode=403;return Task.CompletedTask;};
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o=>{
    o.RejectionStatusCode=429;
    o.AddPolicy("accounts",ctx=>RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString()??"local",_=>new FixedWindowRateLimiterOptions{PermitLimit=30,Window=TimeSpan.FromMinutes(5),QueueLimit=0}));
});
builder.Services.AddSingleton(new PasswordHasher<string>());
var app=builder.Build();
using(var scope=app.Services.CreateScope())
{
    var db=scope.ServiceProvider.GetRequiredService<Database>();
    db.Transaction(()=>Nutrition.Initialize(db,Path.Combine(app.Environment.ContentRootPath,"Data")));
}
app.Use(async(ctx,next)=>{
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Referrer-Policy"]="same-origin";
    ctx.Response.Headers["X-Frame-Options"]="DENY";
    if(ctx.Request.Path.StartsWithSegments("/api"))
    {
        ctx.Response.Headers.CacheControl="no-store";
        if(!HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers["X-Asono-Request"]!="workspace"){ctx.Response.StatusCode=403;return;}
    }
    await next();
});
app.UseDefaultFiles();app.UseStaticFiles();app.UseRouting();app.UseRateLimiter();app.UseAuthentication();app.UseAuthorization();
string UserId(HttpContext ctx)=>ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
async Task SignIn(HttpContext ctx,string id){
    var identity=new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,id)],CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(new ClaimsPrincipal(identity));
}
var auth=app.MapGroup("/api/auth").RequireRateLimiting("accounts");
auth.MapPost("/register",async(Account a,HttpContext ctx,Database db,PasswordHasher<string> hasher)=>{
    string email=(a.Email??"").Trim().ToLowerInvariant();
    if(email.Length>254||!MailAddress.TryCreate(email,out var address)||address.Address!=email||!email.Contains('@')||a.Password is not {Length:>=12 and <=128}) return Results.BadRequest("Enter a valid email and a password of 12 to 128 characters.");
    string id=Guid.NewGuid().ToString();
    var rows=db.Rows("INSERT INTO users(id,email,password_hash) VALUES (?,?,?) ON CONFLICT(email) DO NOTHING RETURNING id",id,email,hasher.HashPassword(id,a.Password));
    if(rows.Count==0)return Results.Conflict("That email already has an account. Sign in to continue.");
    await SignIn(ctx,id);return Results.Ok();
});
auth.MapPost("/login",async(Account a,HttpContext ctx,Database db,PasswordHasher<string> hasher)=>{
    if(string.IsNullOrWhiteSpace(a.Email)||a.Password is not {Length:>0 and <=128})return Results.Unauthorized();
    var row=db.Rows("SELECT id,password_hash FROM users WHERE email=?",a.Email.Trim().ToLowerInvariant()).SingleOrDefault();
    if(row==null||hasher.VerifyHashedPassword(row[0],row[1],a.Password)==PasswordVerificationResult.Failed)return Results.Unauthorized();
    await SignIn(ctx,row[0]);return Results.Ok();
});
var api=app.MapGroup("/api").RequireAuthorization();
api.MapPost("/logout",async(HttpContext ctx)=>{await ctx.SignOutAsync();return Results.Ok();});
api.MapGet("/workspace",(HttpContext ctx,Database db)=>{
    var profile=Nutrition.GetProfile(db,UserId(ctx)); var products=Nutrition.Products(db,UserId(ctx));var rules=Nutrition.Rules(db);
    return Results.Ok(new {profile,products,conditions=Nutrition.Conditions,allergies=Nutrition.Allergies,analyses=profile==null?[]:products.Select(p=>Nutrition.Analyze(p,profile,rules)).ToArray()});
});
api.MapPut("/profile",(Profile profile,HttpContext ctx,Database db)=>{
    if(!profile.Valid())return Results.BadRequest("Check the profile fields and select valid conditions and allergies.");
    Nutrition.SaveProfile(db,UserId(ctx),profile);return Results.Ok();
});
api.MapGet("/products",(string? q,HttpContext ctx,Database db)=>Nutrition.Products(db,UserId(ctx)).Where(p=>p.Name.Contains(q??"",StringComparison.OrdinalIgnoreCase)));
api.MapPost("/products",(PackageLabel label,HttpContext ctx,Database db)=>{
    if(!label.Valid())return Results.BadRequest("Check the label amounts, serving size, ingredients and declared allergens.");
    int id=label.Save(db,UserId(ctx));
    return Results.Created("/api/analysis/"+id,new {id});
});
api.MapGet("/analysis/{id:int}",(int id,HttpContext ctx,Database db)=>{
    var profile=Nutrition.GetProfile(db,UserId(ctx));if(profile==null)return Results.Conflict("Save a health profile first.");
    var p=Nutrition.Products(db,UserId(ctx)).FirstOrDefault(x=>x.Id==id);return p==null?Results.NotFound():Results.Ok(Nutrition.Analyze(p,profile,Nutrition.Rules(db)));
});
api.MapGet("/diary",(DateOnly day,HttpContext ctx,Database db)=>{
    var rows=db.Rows("SELECT id,day,product_id,quantity FROM servings WHERE user_id=? AND day=? ORDER BY id",UserId(ctx),day.ToString("yyyy-MM-dd"));
    return rows.Select(r=>new Serving(Guid.Parse(r[0]),DateOnly.Parse(r[1]),int.Parse(r[2]),double.Parse(r[3],System.Globalization.CultureInfo.InvariantCulture)));
});
api.MapPost("/diary",(Serving entry,HttpContext ctx,Database db)=>{
    if(entry.Id==Guid.Empty||entry.Qty is <0.25 or >100||entry.Qty*4!=Math.Truncate(entry.Qty*4)||entry.Day==default||db.Rows("SELECT id FROM products WHERE id=? AND (owner_id IS NULL OR owner_id=?)",entry.Pid,UserId(ctx)).Count==0)return Results.BadRequest("Choose a valid product, date and serving quantity.");
    string user=UserId(ctx),id=entry.Id.ToString(),day=entry.Day.ToString("yyyy-MM-dd");
    db.Exec("INSERT INTO servings(id,user_id,day,product_id,quantity) VALUES (?,?,?,?,?) ON CONFLICT(user_id,id) DO NOTHING",id,user,day,entry.Pid,entry.Qty);
    if(db.Rows("SELECT id FROM servings WHERE user_id=? AND id=? AND day=? AND product_id=? AND quantity=?",user,id,day,entry.Pid,entry.Qty).Count==0)return Results.Conflict("A different entry already uses this ID.");
    return Results.Ok();
});
api.MapDelete("/diary/{id:guid}",(Guid id,HttpContext ctx,Database db)=>{db.Exec("DELETE FROM servings WHERE user_id=? AND id=?",UserId(ctx),id.ToString());return Results.NoContent();});
app.Run();
