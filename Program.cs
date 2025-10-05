using System.Text.Json;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// JSON camelCase
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

// EF Core - SQLite
builder.Services.AddDbContext<AppDb>(o =>
    o.UseSqlite("Data Source=data/app.db"));

var app = builder.Build();
Directory.CreateDirectory("data");

// Statik dosyalar (wwwroot/index.html + assetler)
app.UseDefaultFiles();
app.UseStaticFiles();

// DB init
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    db.Database.EnsureCreated();
}

// ---------- API'ler ----------

// Baþvuru oluþtur (Randevu/Invite tarafýndan)
app.MapPost("/api/basvuru", async (BasvuruDto dto, AppDb db) =>
{
    var refNo = $"REF-{Random.Shared.Next(1000, 9999)}";
    var b = new Basvuru
    {
        Referans = refNo,
        Firma = dto.Firma,
        VergiNo = dto.VergiNo,
        YetkiliAdi = dto.YetkiliAdi,
        Iletisim = dto.Iletisim,
        Bolum = dto.Bolum,
        BolumPersoneli = dto.BolumPersoneli,
        ZiyaretTarih = dto.Tarih,
        ZiyaretSaat = dto.Saat,
        Aciklama = dto.Aciklama,
        Durum = "Incelemede",
        Personeller = dto.Personeller?.Select(x => new Personel { AdSoyad = x.AdSoyad, Kimlik = x.Kimlik, Telefon = x.Telefon }).ToList() ?? new(),
        Araclar = dto.Araclar?.Select(x => new Arac { Plaka = x.Plaka, Sofor = x.Sofor }).ToList() ?? new(),
        Evraklar = dto.Evraklar?.Select(x => new Evrak { Tur = x.Tur, GecerlilikBitis = x.GecerlilikBitis, DosyaAdi = x.DosyaAdi }).ToList() ?? new()
    };
    db.Basvurular.Add(b);
    await db.SaveChangesAsync();
    return Results.Ok(new { referans = refNo, id = b.Id });
});

// Onay bekleyen/son baþvurular listesi (özet)
app.MapGet("/api/basvurular", async (AppDb db) =>
    await db.Basvurular
        .OrderByDescending(x => x.Id)
        .Select(x => new
        {
            x.Id,
            x.Referans,
            x.Firma,
            x.Bolum,
            x.ZiyaretTarih,
            x.Durum
        })
        .ToListAsync());

// Tek baþvuru detay (düzenleme modali)
app.MapGet("/api/basvuru/{id:int}", async (int id, AppDb db) =>
{
    var b = await db.Basvurular
        .Include(x => x.Personeller)
        .Include(x => x.Araclar)
        .Include(x => x.Evraklar)
        .FirstOrDefaultAsync(x => x.Id == id);

    return b is null ? Results.NotFound() : Results.Ok(b);
});

// Baþvuru güncelle (detay/düzenle kaydet)
app.MapPut("/api/basvuru/{id:int}", async (int id, BasvuruDto dto, AppDb db) =>
{
    var b = await db.Basvurular
        .Include(x => x.Personeller)
        .Include(x => x.Araclar)
        .Include(x => x.Evraklar)
        .FirstOrDefaultAsync(x => x.Id == id);

    if (b is null) return Results.NotFound();

    b.Firma = dto.Firma;
    b.VergiNo = dto.VergiNo;
    b.YetkiliAdi = dto.YetkiliAdi;
    b.Iletisim = dto.Iletisim;
    b.Bolum = dto.Bolum;
    b.BolumPersoneli = dto.BolumPersoneli;
    b.ZiyaretTarih = dto.Tarih;
    b.ZiyaretSaat = dto.Saat;
    b.Aciklama = dto.Aciklama;

    // çocuk kayýtlarý sýfýrla/yenile
    db.Personeller.RemoveRange(b.Personeller);
    db.Araclar.RemoveRange(b.Araclar);
    db.Evraklar.RemoveRange(b.Evraklar);

    b.Personeller = dto.Personeller?.Select(x => new Personel { AdSoyad = x.AdSoyad, Kimlik = x.Kimlik, Telefon = x.Telefon }).ToList() ?? new();
    b.Araclar = dto.Araclar?.Select(x => new Arac { Plaka = x.Plaka, Sofor = x.Sofor }).ToList() ?? new();
    b.Evraklar = dto.Evraklar?.Select(x => new Evrak { Tur = x.Tur, GecerlilikBitis = x.GecerlilikBitis, DosyaAdi = x.DosyaAdi }).ToList() ?? new();

    await db.SaveChangesAsync();
    return Results.NoContent();
});

// Onay / Red
app.MapPost("/api/basvurular/{id:int}/onay", async (int id, AppDb db) =>
{
    var b = await db.Basvurular.FindAsync(id);
    if (b is null) return Results.NotFound();
    b.Durum = "Onayli";
    await db.SaveChangesAsync();
    return Results.NoContent();
});
app.MapPost("/api/basvurular/{id:int}/red", async (int id, AppDb db) =>
{
    var b = await db.Basvurular.FindAsync(id);
    if (b is null) return Results.NotFound();
    b.Durum = "Red";
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// Giriþ listesi: Onaylý + Ýçeride
app.MapGet("/api/giris-liste", async (string? q, AppDb db) =>
{
    q ??= "";
    q = q.ToLower();

    var list = await db.Basvurular
        .Where(x => x.Durum == "Onayli" || x.Durum == "Iceride")
        .Select(x => new
        {
            x.Id,
            x.Referans,
            x.Firma,
            x.Bolum,
            x.ZiyaretTarih,
            Durum = x.Durum
        })
        .ToListAsync();

    list = list.Where(x =>
        string.IsNullOrWhiteSpace(q) ||
        (x.Referans?.ToLower().Contains(q) == true) ||
        (x.Firma?.ToLower().Contains(q) == true) ||
        (x.Bolum?.ToLower().Contains(q) == true)
    ).ToList();

    return Results.Ok(list);
});

// Giriþ ver
app.MapPost("/api/giris/{id:int}", async (int id, AppDb db) =>
{
    var b = await db.Basvurular.FindAsync(id);
    if (b is null) return Results.NotFound();
    b.Durum = "Iceride";
    b.GirisZamani = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// Çýkýþ ver
app.MapPost("/api/cikis/{id:int}", async (int id, AppDb db) =>
{
    var b = await db.Basvurular.FindAsync(id);
    if (b is null) return Results.NotFound();
    b.Durum = "Tamamlandi";
    b.CikisZamani = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// Ýçeridekiler
app.MapGet("/api/iceride", async (AppDb db) =>
    await db.Basvurular
        .Where(x => x.Durum == "Iceride")
        .OrderByDescending(x => x.GirisZamani)
        .Select(x => new
        {
            x.Id,
            x.Firma,
            Kisi = "-",   // Ýsterseniz Personeller'den birini gösterebilirsiniz
            Plaka = "-",  // Ýsterseniz Araclar'dan birini gösterebilirsiniz
            x.Bolum,
            GirisZamani = x.GirisZamani
        })
        .ToListAsync());

// Günlük çýkýþ yapanlar (dashboard için)
app.MapGet("/api/gunluk-cikis", async (AppDb db) =>
{
    var today = DateTime.UtcNow.Date;
    return await db.Basvurular
        .Where(x => x.CikisZamani != null && x.CikisZamani.Value.Date == today)
        .OrderByDescending(x => x.CikisZamani)
        .Select(x => new
        {
            x.Firma,
            Kisi = "-",
            x.Bolum,
            CikisZamani = x.CikisZamani
        })
        .ToListAsync();
});

// Dashboard metrikleri
app.MapGet("/api/dashboard", async (AppDb db) =>
{
    var today = DateTime.UtcNow.Date;
    var next7 = today.AddDays(7);

    var plannedToday = await db.Basvurular.CountAsync(x => x.ZiyaretTarih != null && x.ZiyaretTarih.Value.Date == today);
    var pendingCount = await db.Basvurular.CountAsync(x => x.Durum == "Incelemede");
    var expiringEvrakCount = await db.Evraklar.CountAsync(e => e.GecerlilikBitis != null && e.GecerlilikBitis.Value.Date >= today && e.GecerlilikBitis.Value.Date <= next7);

    var alerts = new List<string>();
    if (expiringEvrakCount > 0) alerts.Add($"{expiringEvrakCount} evrakýn geçerlilik süresi 7 gün içinde doluyor.");
    if (pendingCount > 0) alerts.Add($"{pendingCount} baþvuru onay bekliyor.");

    return Results.Ok(new
    {
        plannedToday,
        pendingCount,
        expiringEvrakCount,
        alerts
    });
});

app.Run();


// ---------- Modeller / DbContext ve DTO'lar (TÜM TÝP BÝLDÝRÝMLERÝ EN ALTA) ----------

class AppDb : DbContext
{
    public AppDb(DbContextOptions<AppDb> o) : base(o) { }
    public DbSet<Basvuru> Basvurular => Set<Basvuru>();
    public DbSet<Personel> Personeller => Set<Personel>();
    public DbSet<Arac> Araclar => Set<Arac>();
    public DbSet<Evrak> Evraklar => Set<Evrak>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Personel>().HasOne(p => p.Basvuru).WithMany(x => x.Personeller).HasForeignKey(p => p.BasvuruId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Arac>().HasOne(p => p.Basvuru).WithMany(x => x.Araclar).HasForeignKey(p => p.BasvuruId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Evrak>().HasOne(p => p.Basvuru).WithMany(x => x.Evraklar).HasForeignKey(p => p.BasvuruId).OnDelete(DeleteBehavior.Cascade);
    }
}

class Basvuru
{
    public int Id { get; set; }
    public string Referans { get; set; } = "";
    public string Firma { get; set; } = "";
    public string? VergiNo { get; set; }
    public string? YetkiliAdi { get; set; }
    public string? Iletisim { get; set; }
    public string? Bolum { get; set; }
    public string? BolumPersoneli { get; set; }
    public DateTime? ZiyaretTarih { get; set; }
    public string? ZiyaretSaat { get; set; }
    public string? Aciklama { get; set; }
    public string Durum { get; set; } = "Incelemede";
    public DateTime? GirisZamani { get; set; }
    public DateTime? CikisZamani { get; set; }
    public List<Personel> Personeller { get; set; } = new();
    public List<Arac> Araclar { get; set; } = new();
    public List<Evrak> Evraklar { get; set; } = new();
}
class Personel
{
    public int Id { get; set; }
    public int BasvuruId { get; set; }
    public Basvuru Basvuru { get; set; } = default!;
    public string AdSoyad { get; set; } = "";
    public string? Kimlik { get; set; }
    public string? Telefon { get; set; }
}
class Arac
{
    public int Id { get; set; }
    public int BasvuruId { get; set; }
    public Basvuru Basvuru { get; set; } = default!;
    public string Plaka { get; set; } = "";
    public string? Sofor { get; set; }
}
class Evrak
{
    public int Id { get; set; }
    public int BasvuruId { get; set; }
    public Basvuru Basvuru { get; set; } = default!;
    public string Tur { get; set; } = "";
    public DateTime? GecerlilikBitis { get; set; }
    public string? DosyaAdi { get; set; }
}

// ---- DTO'lar (en altta) ----
record PersonelDto(string AdSoyad, string? Kimlik, string? Telefon);
record AracDto(string Plaka, string? Sofor);
record EvrakDto(string Tur, DateTime? GecerlilikBitis, string? DosyaAdi);

record BasvuruDto(
    string Firma,
    string? VergiNo,
    string? YetkiliAdi,
    string? Iletisim,
    string? Bolum,
    string? BolumPersoneli,
    DateTime? Tarih,
    string? Saat,
    string? Aciklama,
    List<PersonelDto>? Personeller,
    List<AracDto>? Araclar,
    List<EvrakDto>? Evraklar);
