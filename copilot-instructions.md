
Build a clean, production-oriented .NET 10 solution that prioritizes correctness, maintainability, and simplicity over unnecessary complexity.
Use clear separation between Domain, Application, Infrastructure, and API concerns.
Treat message processing as a distributed-systems problem, with idempotency, optimistic concurrency, duplicate handling, and version ordering considered first-class requirements.
Implement business rules exactly as specified and ensure all applicable rejection reasons are returned.
Prefer simple, testable services and explicit domain logic over excessive abstractions or framework-driven designs.
Use SQLite with EF Core and optimistic concurrency controls to prevent capacity oversubscription during concurrent processing.
