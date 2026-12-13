var builder = DistributedApplication.CreateBuilder(args);

// Thêm PostgreSQL container (tách database netops độc lập với keycloak)
var postgres = builder.AddPostgres("postgres")
                      .WithDataVolume("netops-postgres-data");
var netopsDb = postgres.AddDatabase("netopsdb", "netops");

// Thêm rabbitMQ container với plugin quản lý
var rabbitmq = builder.AddRabbitMQ("rabbitmq")
                      .WithManagementPlugin();

// === [CK12] START ===
// Đồng bộ cơ chế --import-realm giống compose.yaml cho môi trường Dev Aspire (chỉ import khi volume netops-keycloak-data chưa có realm netops).
// Tuyệt đối không đưa App Password vào realm-export.json; cấu hình SMTP nhập qua Admin Console sau khi container khởi chạy.
var realmExportPath = Path.GetFullPath(
    Path.Combine(builder.AppHostDirectory, "..", "..", "infra", "keycloak", "realm-export.json")); // [CK12]

// Thêm keycloak container (vì nuget package chưa có, nên phải kéo image chính thức của RED HAT về)
// Keycloak 26 dùng biến KC_BOOTSTRAP_ADMIN_* thay cho KEYCLOAK_ADMIN cũ (đồng bộ với compose.yaml)
var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.1")
                      .WithVolume(name: "netops-keycloak-data", target: "/opt/keycloak/data")
                      .WithBindMount(realmExportPath, "/opt/keycloak/data/import/realm-export.json", isReadOnly: true) // [CK12]
                      .WithHttpEndpoint(port: 8080, targetPort: 8080, name: "http")
                      .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
                      .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
                      .WithArgs("start-dev", "--import-realm"); // [CK12]
// === [CK12] END ===

// Thêm Prometheus container để thu thập và lưu trữ time-series metrics
var prometheus = builder.AddContainer("prometheus", "prom/prometheus", "v3.0.0")
                        .WithHttpEndpoint(port: 9090, targetPort: 9090, name: "http")
                        .WithArgs(
                      // Chỉ định đường dẫn tới file cấu hình của Prometheus bên trong container
                      "--config.file=/etc/prometheus/prometheus.yml",
                      // Chỉ định thư mục lưu trữ cơ sở dữ liệu chuỗi thời gian
                      "--storage.tsdb.path=/prometheus",
                      //  Mặc định Prometheus hoạt động theo cơ thế Pull, nhưng ta có thể config prometheus để 
                      // Bật tính năng tiếp nhận dữ liệu do Agents đẩy trực tiếp theo chuẩn OpenTelemetry
                      "--web.enable-otlp-receiver"
                        );

builder.AddProject<Projects.NetOps_Server>("server")
       // Truyền connection string netopsdb từ PostgreSQL vào NetOps.Server
       .WithReference(netopsDb)
       .WaitFor(netopsDb)
       // Thư viện AddRabbitMQ tự động tạo ra connection string cho rabbitMQ
       .WithReference(rabbitmq)
       // keycloak đang là 1 conatainer nên cần phải tham chiếu đến endpoint của nó để server có thể kết nối
       .WithReference(keycloak.GetEndpoint("http"))
       // Prometheus container cũng là container nên tham chiếu qua endpoint HTTP cổng 9090
       .WithReference(prometheus.GetEndpoint("http"));

builder.Build().Run();
