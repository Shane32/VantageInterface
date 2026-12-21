using GraphQL;
using VantageInterface;

namespace VantageServer.Types
{
    public class House
    {
        private readonly HouseConfiguration _houseConfiguration;
        private readonly VConnectionManager _connections;
        public string Name => _houseConfiguration.Name;
        public string Id => _houseConfiguration.Id;
        public string IpAddress => _houseConfiguration.IPAddress;

        public House(HouseConfiguration houseConfig, VConnectionManager connections)
        {
            _houseConfiguration = houseConfig;
            _connections = connections;
        }

        public async Task<Load> Load([Id] int id, CancellationToken cancellationToken)
        {
            await using var connection = await _connections.AcquireAsync(IpAddress, cancellationToken);
            await using var control = new VControl(connection);
            return new Load(id, await control.Get.LoadAsync(id, cancellationToken));
        }

        public async Task<List<Load>> Loads([Id] IEnumerable<int> ids, CancellationToken cancellationToken)
        {
            var list = new List<Load>();
            using var enumerator = ids.GetEnumerator();
            if (!enumerator.MoveNext())
                return list;

            await using var connection = await _connections.AcquireAsync(IpAddress, cancellationToken);
            await using var control = new VControl(connection);
            do {
                var id = enumerator.Current;
                list.Add(new Load(id, await control.Get.LoadAsync(id, cancellationToken)));
            } while (enumerator.MoveNext());

            return list;
        }
    }
}
